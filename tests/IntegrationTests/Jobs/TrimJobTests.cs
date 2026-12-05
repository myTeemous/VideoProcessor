using System.Net.Http.Json;
using Azure.Storage.Blobs;
using VideoProcessor.IntegrationTests.Harness;
using static VideoProcessor.IntegrationTests.Jobs.JobApi;
using static VideoProcessor.IntegrationTests.Videos.VideoApi;

namespace VideoProcessor.IntegrationTests.Jobs;

[Collection(AppCollection.Name)]
public sealed class TrimJobTests(AppFixture app)
{
    /// <summary>Re-encoded cuts land on frame boundaries, and audio frames add a little; well under one second.</summary>
    private const double DurationTolerance = 0.1;

    [Theory]
    [InlineData("with-audio.mp4", "mp4", "video/mp4", "h264", "aac")]
    [InlineData("clip.webm", "webm", "video/webm", "vp9", "opus")]
    public async Task Trim_job_completes_with_a_video_output_of_end_minus_start_in_the_videos_container(
        string sampleClip, string container, string contentType, string videoCodec, string audioCodec)
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, sampleClip);

        var submitted = await SubmitTrim(client, videoId, startSeconds: 0.5, endSeconds: 1.5);

        submitted.Status.Should().Be("Pending");
        submitted.Operation.Should().Be("Trim");
        submitted.Parameters.StartSeconds.Should().Be(0.5);
        submitted.Parameters.EndSeconds.Should().Be(1.5);

        var job = await PollUntilFinished(app, client, submitted.Id);

        job.Status.Should().Be("Completed", job.ErrorMessage);
        var output = job.Output!;
        output.MediaType.Should().Be("Video");
        output.ContentType.Should().Be(contentType);
        output.Metadata.Container.Should().Be(container);
        output.Metadata.DurationSeconds.Should().BeApproximately(1.0, DurationTolerance);
        output.Metadata.Width.Should().Be(320);
        output.Metadata.Height.Should().Be(240);
        output.Metadata.VideoCodec.Should().Be(videoCodec);
        output.Metadata.AudioCodec.Should().Be(audioCodec);
        output.Metadata.FrameRate.Should().BePositive();
        output.Metadata.Bitrate.Should().BePositive();
        app.JobWorkingDirectoryExists(job.Id).Should().BeFalse("the working directory is deleted after every Job");

        var download = (await client.GetFromJsonAsync<DownloadLink>($"/jobs/{job.Id}/output/download"))!;
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.{container}");
        try
        {
            await new BlobClient(download.Url).DownloadToAsync(path);

            var probe = await app.ProbeAsync(path);
            probe.Container.Should().Be(container);
            probe.Duration!.Value.TotalSeconds.Should().BeApproximately(1.0, DurationTolerance);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Trim_of_a_video_without_audio_completes_with_a_video_only_output()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "no-audio.mp4");

        var submitted = await SubmitTrim(client, videoId, startSeconds: 1.0, endSeconds: 2.0);
        var job = await PollUntilFinished(app, client, submitted.Id);

        job.Status.Should().Be("Completed", job.ErrorMessage);
        job.Output!.Metadata.HasAudio.Should().BeFalse();
        job.Output.Metadata.DurationSeconds.Should().BeApproximately(1.0, DurationTolerance);
    }
}
