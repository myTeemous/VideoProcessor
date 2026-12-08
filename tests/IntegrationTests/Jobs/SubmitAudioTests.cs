using System.Net;
using System.Net.Http.Json;
using VideoProcessor.IntegrationTests.Harness;
using static VideoProcessor.IntegrationTests.Jobs.JobApi;
using static VideoProcessor.IntegrationTests.Videos.VideoApi;

namespace VideoProcessor.IntegrationTests.Jobs;

[Collection(AppCollection.Name)]
public sealed class SubmitAudioTests(AppFixture app)
{
    [Fact]
    public async Task Submitted_job_is_pending_with_a_location_header_pointing_at_it()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "with-audio.mp4");

        var response = await client.PostAsync($"/videos/{videoId}/audio", content: null);

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var job = (await response.Content.ReadFromJsonAsync<JobView>())!;
        job.Status.Should().Be("Pending");
        job.Operation.Should().Be("AudioExtraction");
        job.VideoId.Should().Be(videoId);
        response.Headers.Location.Should().Be(new Uri($"/jobs/{job.Id}", UriKind.Relative));
        var fetched = (await client.GetFromJsonAsync<JobView>(response.Headers.Location))!;
        fetched.Parameters.Should().Be(new ParametersView("AudioExtraction", null));
    }

    [Fact]
    public async Task Audio_extraction_from_a_video_without_an_audio_stream_returns_400()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "no-audio.mp4");

        var response = await client.PostAsync($"/videos/{videoId}/audio", content: null);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = (await response.Content.ReadFromJsonAsync<ValidationProblem>())!;
        problem.Code.Should().Be("video.no_audio");
        problem.Errors.Should().ContainKey("video", "the same shape as every other 400, though the request has no fields");
        var jobs = (await client.GetFromJsonAsync<JobPage>($"/jobs?videoId={videoId}"))!;
        jobs.Items.Should().BeEmpty("a refused request creates no Job");
    }

    [Fact]
    public async Task Audio_extraction_from_a_video_awaiting_upload_returns_409()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var slot = await CreateSlotAndUpload(client, "with-audio.mp4");

        var response = await client.PostAsync($"/videos/{slot.VideoId}/audio", content: null);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Audio_extraction_from_a_rejected_video_returns_409()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "not-a-video.mp4");

        var response = await client.PostAsync($"/videos/{videoId}/audio", content: null);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Audio_extraction_from_another_users_video_returns_404()
    {
        var owner = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(owner, "with-audio.mp4");
        var someoneElse = await app.CreateAuthenticatedClientAsync();

        var response = await someoneElse.PostAsync($"/videos/{videoId}/audio", content: null);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private sealed record ValidationProblem(string Code, Dictionary<string, string[]> Errors);

    private sealed record JobPage(IReadOnlyList<JobView> Items);
}
