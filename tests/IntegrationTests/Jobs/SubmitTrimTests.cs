using System.Net;
using System.Net.Http.Json;
using VideoProcessor.IntegrationTests.Harness;
using static VideoProcessor.IntegrationTests.Jobs.JobApi;
using static VideoProcessor.IntegrationTests.Videos.VideoApi;

namespace VideoProcessor.IntegrationTests.Jobs;

[Collection(AppCollection.Name)]
public sealed class SubmitTrimTests(AppFixture app)
{
    [Theory]
    [InlineData(-0.5, 1.0, "startSeconds")]
    [InlineData(1.0, 1.0, "endSeconds")] // end must come after start
    [InlineData(1.5, 0.5, "endSeconds")]
    [InlineData(0.5, 2.5, "endSeconds")] // with-audio.mp4 is 2 seconds long
    public async Task Invalid_start_or_end_returns_400_with_a_field_error(
        double startSeconds, double endSeconds, string field)
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "with-audio.mp4");

        var response = await client.PostAsJsonAsync($"/videos/{videoId}/trim", new { startSeconds, endSeconds });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblem>();
        problem!.Errors.Should().ContainKey(field);
    }

    [Fact]
    public async Task End_at_exactly_the_videos_duration_is_accepted()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "with-audio.mp4");

        var job = await SubmitTrim(client, videoId, startSeconds: 0.0, endSeconds: 2.0);

        job.Status.Should().Be("Pending");
    }

    [Fact]
    public async Task Trim_of_a_video_awaiting_upload_returns_409()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var slot = await CreateSlotAndUpload(client, "with-audio.mp4");

        var response = await client.PostAsJsonAsync(
            $"/videos/{slot.VideoId}/trim", new { startSeconds = 0.0, endSeconds = 1.0 });

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Trim_of_a_rejected_video_returns_409()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "not-a-video.mp4");

        var response = await client.PostAsJsonAsync(
            $"/videos/{videoId}/trim", new { startSeconds = 0.0, endSeconds = 1.0 });

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Trim_of_a_ready_video_in_a_container_trim_cannot_write_returns_409()
    {
        // An operator can allow containers at upload that Trim has no encoding for.
        var client = await app.CreateAuthenticatedClientAsync(new Dictionary<string, string?>
        {
            ["Uploads:AllowedContainers:0"] = "3gp",
        });
        var videoId = await UploadVideo(client, "disallowed-container.3gp");

        var response = await client.PostAsJsonAsync(
            $"/videos/{videoId}/trim", new { startSeconds = 0.0, endSeconds = 0.5 });

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Trim_of_another_users_video_returns_404()
    {
        var owner = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(owner, "with-audio.mp4");
        var someoneElse = await app.CreateAuthenticatedClientAsync();

        var response = await someoneElse.PostAsJsonAsync(
            $"/videos/{videoId}/trim", new { startSeconds = 0.0, endSeconds = 1.0 });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Submitted_job_is_returned_with_a_location_header_pointing_at_it()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "with-audio.mp4");

        var response = await client.PostAsJsonAsync(
            $"/videos/{videoId}/trim", new { startSeconds = 0.25, endSeconds = 1.75 });

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var job = (await response.Content.ReadFromJsonAsync<JobView>())!;
        response.Headers.Location.Should().Be(new Uri($"/jobs/{job.Id}", UriKind.Relative));
        var fetched = (await client.GetFromJsonAsync<JobView>(response.Headers.Location))!;
        fetched.Parameters.Should().Be(new ParametersView("Trim", null, 0.25, 1.75));
    }

    private sealed record ValidationProblem(Dictionary<string, string[]> Errors);
}
