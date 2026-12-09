using System.Net.Http.Json;
using Azure.Storage.Blobs;
using VideoProcessor.IntegrationTests.Harness;
using static VideoProcessor.IntegrationTests.Jobs.JobApi;
using static VideoProcessor.IntegrationTests.Videos.VideoApi;

namespace VideoProcessor.IntegrationTests.Jobs;

[Collection(AppCollection.Name)]
public sealed class CompressJobTests(AppFixture app)
{
    /// <summary>Re-encoding can shift the last frame and audio padding a little; well under one second.</summary>
    private const double DurationTolerance = 0.1;

    [Theory]
    [InlineData("with-audio.mp4")]
    [InlineData("clip.webm")] // a Video in another container still compresses to an MP4
    public async Task Compress_job_completes_with_an_h264_aac_mp4_of_the_whole_video(string sampleClip)
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, sampleClip);
        var source = await app.ProbeAsync(SampleClip(sampleClip));

        var submitted = await SubmitCompress(client, videoId, crf: 28, preset: "veryfast");
        var job = await PollUntilFinished(app, client, submitted.Id);

        job.Status.Should().Be("Completed", job.ErrorMessage);
        var output = job.Output!;
        output.MediaType.Should().Be("Video");
        output.ContentType.Should().Be("video/mp4");
        output.Metadata.Container.Should().Be("mp4");
        output.Metadata.VideoCodec.Should().Be("h264");
        output.Metadata.AudioCodec.Should().Be("aac");
        output.Metadata.Width.Should().Be(source.Width);
        output.Metadata.Height.Should().Be(source.Height);
        output.Metadata.DurationSeconds.Should().BeApproximately(source.Duration!.Value.TotalSeconds, DurationTolerance);
        output.Metadata.FrameRate.Should().BePositive();
        output.Metadata.Bitrate.Should().BePositive();
        app.JobWorkingDirectoryExists(job.Id).Should().BeFalse("the working directory is deleted after every Job");

        var download = (await client.GetFromJsonAsync<DownloadLink>($"/jobs/{job.Id}/output/download"))!;
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.mp4");
        try
        {
            await new BlobClient(download.Url).DownloadToAsync(path);

            var probe = await app.ProbeAsync(path);
            probe.Container.Should().Be("mp4");
            probe.VideoCodec.Should().Be("h264");
            probe.Duration!.Value.TotalSeconds.Should().BeApproximately(
                source.Duration.Value.TotalSeconds, DurationTolerance);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task A_higher_crf_produces_a_smaller_output()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "with-audio.mp4");

        var best = await PollUntilFinished(
            app, client, (await SubmitCompress(client, videoId, crf: 18, preset: "medium")).Id);
        var smallest = await PollUntilFinished(
            app, client, (await SubmitCompress(client, videoId, crf: 35, preset: "medium")).Id);

        best.Status.Should().Be("Completed", best.ErrorMessage);
        smallest.Status.Should().Be("Completed", smallest.ErrorMessage);
        smallest.Output!.Size.Should().BeLessThan(best.Output!.Size);
    }
}
