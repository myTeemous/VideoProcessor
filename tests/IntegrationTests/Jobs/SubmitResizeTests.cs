using System.Net;
using System.Net.Http.Json;
using VideoProcessor.IntegrationTests.Harness;
using static VideoProcessor.IntegrationTests.Jobs.JobApi;
using static VideoProcessor.IntegrationTests.Videos.VideoApi;

namespace VideoProcessor.IntegrationTests.Jobs;

[Collection(AppCollection.Name)]
public sealed class SubmitResizeTests(AppFixture app)
{
    [Fact]
    public async Task Submitted_job_is_pending_with_the_proportional_even_width_and_a_location_header_pointing_at_it()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "wide-480p.mp4"); // 854x480

        var response = await client.PostAsJsonAsync($"/videos/{videoId}/resize", new { height = 360 });

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var job = (await response.Content.ReadFromJsonAsync<JobView>())!;
        job.Status.Should().Be("Pending");
        job.Operation.Should().Be("Resize");
        response.Headers.Location.Should().Be(new Uri($"/jobs/{job.Id}", UriKind.Relative));
        var fetched = (await client.GetFromJsonAsync<JobView>(response.Headers.Location))!;
        fetched.Parameters.Should().Be(new ParametersView("Resize", null, Width: 640, Height: 360));
    }

    [Fact]
    public async Task Height_equal_to_the_videos_height_is_accepted()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "wide-480p.mp4");

        var response = await client.PostAsJsonAsync($"/videos/{videoId}/resize", new { height = 480 });

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var job = (await response.Content.ReadFromJsonAsync<JobView>())!;
        job.Parameters.Should().Be(new ParametersView("Resize", null, Width: 854, Height: 480));
    }

    [Theory]
    [InlineData(240)] // smaller than the Video, but not an allowed height
    [InlineData(481)]
    [InlineData(0)]
    [InlineData(-360)]
    public async Task Height_that_is_not_allowed_returns_400_with_a_field_error(int height)
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "wide-480p.mp4");

        var response = await client.PostAsJsonAsync($"/videos/{videoId}/resize", new { height });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblem>();
        problem!.Errors.Should().ContainKey("height");
    }

    [Fact]
    public async Task Missing_height_returns_400_with_one_field_error()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "wide-480p.mp4");

        var response = await client.PostAsJsonAsync($"/videos/{videoId}/resize", new { });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblem>();
        problem!.Errors.Should().ContainKey("height");
        problem.Errors["height"].Should().ContainSingle();
    }

    [Theory]
    [InlineData("wide-480p.mp4", 720)]
    [InlineData("with-audio.mp4", 360)] // 320x240: smaller than every allowed height
    public async Task Height_larger_than_the_videos_returns_400_with_a_field_error(string sampleClip, int height)
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, sampleClip);

        var response = await client.PostAsJsonAsync($"/videos/{videoId}/resize", new { height });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblem>();
        problem!.Errors.Should().ContainKey("height");
    }

    [Fact]
    public async Task Resize_of_a_video_awaiting_upload_returns_409()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var slot = await CreateSlotAndUpload(client, "wide-480p.mp4");

        var response = await client.PostAsJsonAsync($"/videos/{slot.VideoId}/resize", new { height = 360 });

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Resize_of_a_rejected_video_returns_409()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "not-a-video.mp4");

        var response = await client.PostAsJsonAsync($"/videos/{videoId}/resize", new { height = 360 });

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Resize_of_another_users_video_returns_404()
    {
        var owner = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(owner, "wide-480p.mp4");
        var someoneElse = await app.CreateAuthenticatedClientAsync();

        var response = await someoneElse.PostAsJsonAsync($"/videos/{videoId}/resize", new { height = 360 });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private sealed record ValidationProblem(Dictionary<string, string[]> Errors);
}
