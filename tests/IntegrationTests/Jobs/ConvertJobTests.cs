using System.Net.Http.Json;
using Azure.Storage.Blobs;
using VideoProcessor.IntegrationTests.Harness;
using static VideoProcessor.IntegrationTests.Jobs.JobApi;
using static VideoProcessor.IntegrationTests.Videos.VideoApi;

namespace VideoProcessor.IntegrationTests.Jobs;

[Collection(AppCollection.Name)]
public sealed class ConvertJobTests(AppFixture app)
{
    /// <summary>Re-encoding can shift the last frame and audio padding a little; well under one second.</summary>
    private const double DurationTolerance = 0.1;

    [Theory]
    [InlineData("with-audio.mp4", "webm", "video/webm", "vp9", "opus")]
    [InlineData("clip.webm", "mp4", "video/mp4", "h264", "aac")]
    public async Task Convert_job_completes_with_the_whole_video_in_the_target_container_and_codecs(
        string sampleClip, string target, string contentType, string videoCodec, string audioCodec)
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, sampleClip);
        var source = await app.ProbeAsync(SampleClip(sampleClip));

        var submitted = await SubmitConvert(client, videoId, target);
        var job = await PollUntilFinished(app, client, submitted.Id);

        job.Status.Should().Be("Completed", job.ErrorMessage);
        var output = job.Output!;
        output.MediaType.Should().Be("Video");
        output.ContentType.Should().Be(contentType);
        output.Metadata.Container.Should().Be(target);
        output.Metadata.VideoCodec.Should().Be(videoCodec);
        output.Metadata.AudioCodec.Should().Be(audioCodec);
        output.Metadata.Width.Should().Be(320);
        output.Metadata.Height.Should().Be(240);
        output.Metadata.DurationSeconds.Should().BeApproximately(source.Duration!.Value.TotalSeconds, DurationTolerance);
        output.Metadata.FrameRate.Should().BePositive();
        output.Metadata.Bitrate.Should().BePositive();
        app.JobWorkingDirectoryExists(job.Id).Should().BeFalse("the working directory is deleted after every Job");

        var download = (await client.GetFromJsonAsync<DownloadLink>($"/jobs/{job.Id}/output/download"))!;
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.{target}");
        try
        {
            await new BlobClient(download.Url).DownloadToAsync(path);

            var probe = await app.ProbeAsync(path);
            probe.Container.Should().Be(target);
            probe.VideoCodec.Should().Be(videoCodec);
            probe.AudioCodec.Should().Be(audioCodec);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Convert_of_a_video_without_audio_completes_with_a_video_only_output()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "no-audio.mp4");

        var submitted = await SubmitConvert(client, videoId, "webm");
        var job = await PollUntilFinished(app, client, submitted.Id);

        job.Status.Should().Be("Completed", job.ErrorMessage);
        job.Output!.Metadata.Container.Should().Be("webm");
        job.Output.Metadata.HasAudio.Should().BeFalse();
    }
}
