using System.Net;
using System.Net.Http.Json;
using VideoProcessor.IntegrationTests.Harness;
using static VideoProcessor.IntegrationTests.Jobs.JobApi;
using static VideoProcessor.IntegrationTests.Videos.VideoApi;

namespace VideoProcessor.IntegrationTests.Jobs;

[Collection(AppCollection.Name)]
public sealed class SubmitCompressTests(AppFixture app)
{
    [Theory]
    [InlineData(18, "ultrafast")]
    [InlineData(35, "veryslow")]
    [InlineData(28, "Medium")] // preset names are matched ignoring case
    public async Task Submitted_job_is_pending_and_returned_with_a_location_header_pointing_at_it(int crf, string preset)
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "with-audio.mp4");

        var response = await client.PostAsJsonAsync($"/videos/{videoId}/compress", new { crf, preset });

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var job = (await response.Content.ReadFromJsonAsync<JobView>())!;
        job.Status.Should().Be("Pending");
        job.Operation.Should().Be("Compress");
        job.VideoId.Should().Be(videoId);
        response.Headers.Location.Should().Be(new Uri($"/jobs/{job.Id}", UriKind.Relative));
        var fetched = (await client.GetFromJsonAsync<JobView>(response.Headers.Location))!;
        fetched.Parameters.Should().Be(
            new ParametersView("Compress", null, Crf: crf, Preset: preset.ToLowerInvariant()));
    }

    [Theory]
    [InlineData(17)]
    [InlineData(36)]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Crf_outside_18_to_35_returns_400_with_a_field_error(int crf)
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "with-audio.mp4");

        var response = await client.PostAsJsonAsync($"/videos/{videoId}/compress", new { crf, preset = "medium" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = (await response.Content.ReadFromJsonAsync<ValidationProblem>())!;
        problem.Errors.Should().ContainKey("crf").And.NotContainKey("preset");
    }

    [Theory]
    [InlineData("placebo")] // an x264 preset, but slower than the list allows
    [InlineData("fastest")]
    [InlineData("5")] // an enum member's number, not its name
    [InlineData("")]
    public async Task Preset_outside_the_x264_list_returns_400_with_a_field_error(string preset)
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "with-audio.mp4");

        var response = await client.PostAsJsonAsync($"/videos/{videoId}/compress", new { crf = 23, preset });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = (await response.Content.ReadFromJsonAsync<ValidationProblem>())!;
        problem.Errors.Should().ContainKey("preset").And.NotContainKey("crf");
    }

    [Fact]
    public async Task Missing_crf_and_preset_return_400_with_one_error_for_each()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "with-audio.mp4");

        var response = await client.PostAsJsonAsync($"/videos/{videoId}/compress", new { });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = (await response.Content.ReadFromJsonAsync<ValidationProblem>())!;
        problem.Errors["crf"].Should().ContainSingle();
        problem.Errors["preset"].Should().ContainSingle();
    }

    [Fact]
    public async Task Compress_of_a_video_awaiting_upload_returns_409()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var slot = await CreateSlotAndUpload(client, "with-audio.mp4");

        var response = await client.PostAsJsonAsync(
            $"/videos/{slot.VideoId}/compress", new { crf = 23, preset = "medium" });

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Compress_of_a_rejected_video_returns_409()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "not-a-video.mp4");

        var response = await client.PostAsJsonAsync($"/videos/{videoId}/compress", new { crf = 23, preset = "medium" });

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Compress_of_another_users_video_returns_404()
    {
        var owner = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(owner, "with-audio.mp4");
        var someoneElse = await app.CreateAuthenticatedClientAsync();

        var response = await someoneElse.PostAsJsonAsync(
            $"/videos/{videoId}/compress", new { crf = 23, preset = "medium" });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private sealed record ValidationProblem(Dictionary<string, string[]> Errors);
}
