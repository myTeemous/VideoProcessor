using System.Net;
using System.Net.Http.Json;
using VideoProcessor.IntegrationTests.Harness;
using static VideoProcessor.IntegrationTests.Jobs.JobApi;
using static VideoProcessor.IntegrationTests.Videos.VideoApi;

namespace VideoProcessor.IntegrationTests.Jobs;

[Collection(AppCollection.Name)]
public sealed class SubmitConvertTests(AppFixture app)
{
    [Theory]
    [InlineData("mov")] // a container Videos can be uploaded in, but not one Convert writes
    [InlineData("mkv")]
    [InlineData("mp3")]
    [InlineData("")]
    public async Task Target_other_than_mp4_or_webm_returns_400_with_a_field_error(string container)
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "with-audio.mp4");

        var response = await client.PostAsJsonAsync($"/videos/{videoId}/convert", new { container });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblem>();
        problem!.Errors.Should().ContainKey("container");
    }

    [Fact]
    public async Task Missing_target_returns_400_with_a_field_error()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "with-audio.mp4");

        var response = await client.PostAsJsonAsync($"/videos/{videoId}/convert", new { });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblem>();
        problem!.Errors.Should().ContainKey("container");
        problem.Errors["container"].Should().ContainSingle();
    }

    [Fact]
    public async Task Convert_of_a_video_awaiting_upload_returns_409()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var slot = await CreateSlotAndUpload(client, "with-audio.mp4");

        var response = await client.PostAsJsonAsync($"/videos/{slot.VideoId}/convert", new { container = "webm" });

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Convert_of_a_rejected_video_returns_409()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "not-a-video.mp4");

        var response = await client.PostAsJsonAsync($"/videos/{videoId}/convert", new { container = "webm" });

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Convert_of_another_users_video_returns_404()
    {
        var owner = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(owner, "with-audio.mp4");
        var someoneElse = await app.CreateAuthenticatedClientAsync();

        var response = await someoneElse.PostAsJsonAsync($"/videos/{videoId}/convert", new { container = "webm" });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("mp4")]
    [InlineData("webm")]
    public async Task Submitted_job_is_pending_and_returned_with_a_location_header_pointing_at_it(string container)
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "with-audio.mp4");

        var response = await client.PostAsJsonAsync($"/videos/{videoId}/convert", new { container });

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var job = (await response.Content.ReadFromJsonAsync<JobView>())!;
        job.Status.Should().Be("Pending");
        job.Operation.Should().Be("Convert");
        response.Headers.Location.Should().Be(new Uri($"/jobs/{job.Id}", UriKind.Relative));
        var fetched = (await client.GetFromJsonAsync<JobView>(response.Headers.Location))!;
        fetched.Parameters.Should().Be(new ParametersView("Convert", null, Container: container));
    }

    private sealed record ValidationProblem(Dictionary<string, string[]> Errors);
}
