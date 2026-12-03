using System.Net;
using System.Net.Http.Json;
using VideoProcessor.IntegrationTests.Harness;
using static VideoProcessor.IntegrationTests.Jobs.JobApi;
using static VideoProcessor.IntegrationTests.Videos.VideoApi;

namespace VideoProcessor.IntegrationTests.Jobs;

[Collection(AppCollection.Name)]
public sealed class SubmitThumbnailTests(AppFixture app)
{
    [Theory]
    [InlineData(2.0)] // with-audio.mp4 is 2 seconds long: its end is outside it.
    [InlineData(3.5)]
    [InlineData(-0.5)]
    public async Task Timestamp_outside_the_videos_duration_returns_400_with_a_field_error(double timestampSeconds)
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "with-audio.mp4");

        var response = await client.PostAsJsonAsync($"/videos/{videoId}/thumbnail", new { timestampSeconds });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblem>();
        problem!.Errors.Should().ContainKey("timestampSeconds");
    }

    [Fact]
    public async Task Thumbnail_of_a_video_awaiting_upload_returns_409()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var slot = await CreateSlotAndUpload(client, "with-audio.mp4");

        var response = await client.PostAsJsonAsync($"/videos/{slot.VideoId}/thumbnail", new { timestampSeconds = 1.0 });

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Thumbnail_of_a_rejected_video_returns_409()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "not-a-video.mp4");

        var response = await client.PostAsJsonAsync($"/videos/{videoId}/thumbnail", new { timestampSeconds = 0.0 });

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Thumbnail_of_another_users_video_returns_404()
    {
        var owner = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(owner, "with-audio.mp4");
        var someoneElse = await app.CreateAuthenticatedClientAsync();

        var response = await someoneElse.PostAsJsonAsync($"/videos/{videoId}/thumbnail", new { timestampSeconds = 1.0 });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Another_users_job_and_its_output_download_return_404()
    {
        var owner = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(owner, "with-audio.mp4");
        var job = await SubmitThumbnail(owner, videoId, timestampSeconds: 0.5);
        var someoneElse = await app.CreateAuthenticatedClientAsync();

        var get = await someoneElse.GetAsync($"/jobs/{job.Id}");
        var download = await someoneElse.GetAsync($"/jobs/{job.Id}/output/download");

        get.StatusCode.Should().Be(HttpStatusCode.NotFound);
        download.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Submitted_job_is_returned_with_a_location_header_pointing_at_it()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "with-audio.mp4");

        var response = await client.PostAsJsonAsync($"/videos/{videoId}/thumbnail", new { timestampSeconds = 0.0 });

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var job = (await response.Content.ReadFromJsonAsync<JobView>())!;
        response.Headers.Location.Should().Be(new Uri($"/jobs/{job.Id}", UriKind.Relative));
        var fetched = (await client.GetFromJsonAsync<JobView>(response.Headers.Location))!;
        fetched.Id.Should().Be(job.Id);
        fetched.Parameters.Operation.Should().Be("ThumbnailExtraction");
    }

    private sealed record ValidationProblem(Dictionary<string, string[]> Errors);
}
