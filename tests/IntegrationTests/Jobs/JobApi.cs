using System.Net;
using System.Net.Http.Json;
using VideoProcessor.IntegrationTests.Harness;

namespace VideoProcessor.IntegrationTests.Jobs;

/// <summary>Drives the processing and Jobs endpoints the way a client would.</summary>
internal static class JobApi
{
    public static async Task<JobView> SubmitThumbnail(HttpClient client, Guid videoId, double timestampSeconds)
    {
        var response = await client.PostAsJsonAsync($"/videos/{videoId}/thumbnail", new { timestampSeconds });
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        return (await response.Content.ReadFromJsonAsync<JobView>())!;
    }

    public static async Task<JobView> SubmitTrim(HttpClient client, Guid videoId, double startSeconds, double endSeconds)
    {
        var response = await client.PostAsJsonAsync($"/videos/{videoId}/trim", new { startSeconds, endSeconds });
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        return (await response.Content.ReadFromJsonAsync<JobView>())!;
    }

    public static async Task<JobView> SubmitConvert(HttpClient client, Guid videoId, string container)
    {
        var response = await client.PostAsJsonAsync($"/videos/{videoId}/convert", new { container });
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        return (await response.Content.ReadFromJsonAsync<JobView>())!;
    }

    public static async Task<JobView> SubmitResize(HttpClient client, Guid videoId, int height)
    {
        var response = await client.PostAsJsonAsync($"/videos/{videoId}/resize", new { height });
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        return (await response.Content.ReadFromJsonAsync<JobView>())!;
    }

    public static async Task<JobView> SubmitAudio(HttpClient client, Guid videoId)
    {
        var response = await client.PostAsync($"/videos/{videoId}/audio", content: null);
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        return (await response.Content.ReadFromJsonAsync<JobView>())!;
    }

    public static async Task<JobView> SubmitCompress(HttpClient client, Guid videoId, int crf, string preset)
    {
        var response = await client.PostAsJsonAsync($"/videos/{videoId}/compress", new { crf, preset });
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        return (await response.Content.ReadFromJsonAsync<JobView>())!;
    }

    public static async Task<JobView> GetJob(HttpClient client, Guid jobId) =>
        (await client.GetFromJsonAsync<JobView>($"/jobs/{jobId}"))!;

    /// <summary>
    /// Polls the Job until it is Completed or Failed. Each round advances the Worker's fake clock past its poll
    /// interval, so an idle Worker looks for Pending Jobs again.
    /// </summary>
    public static async Task<JobView> PollUntilFinished(AppFixture app, HttpClient client, Guid jobId)
    {
        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (true)
        {
            var job = (await client.GetFromJsonAsync<JobView>($"/jobs/{jobId}"))!;
            if (job.Status is "Completed" or "Failed")
            {
                return job;
            }

            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"Job {jobId} is still {job.Status}.");
            }

            app.Time.Advance(AppFixture.WorkerPollInterval);
            await Task.Delay(TimeSpan.FromMilliseconds(200));
        }
    }

    public sealed record JobView(
        Guid Id,
        Guid VideoId,
        string Operation,
        ParametersView Parameters,
        string Status,
        string? ErrorMessage,
        DateTimeOffset CreatedAt,
        DateTimeOffset? StartedAt,
        DateTimeOffset? CompletedAt,
        OutputView? Output);

    public sealed record ParametersView(
        string Operation,
        double? TimestampSeconds,
        double? StartSeconds = null,
        double? EndSeconds = null,
        string? Container = null,
        int? Width = null,
        int? Height = null,
        int? Crf = null,
        string? Preset = null);

    public sealed record OutputView(string MediaType, long Size, string ContentType, MetadataView Metadata);

    public sealed record MetadataView(
        string Container,
        int? Width,
        int? Height,
        double? DurationSeconds = null,
        string? VideoCodec = null,
        string? AudioCodec = null,
        long? Bitrate = null,
        double? FrameRate = null,
        bool HasAudio = false);

    public sealed record DownloadLink(Uri Url, DateTimeOffset ExpiresAt);
}
