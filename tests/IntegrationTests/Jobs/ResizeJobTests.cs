using System.Net.Http.Json;
using Azure.Storage.Blobs;
using VideoProcessor.IntegrationTests.Harness;
using static VideoProcessor.IntegrationTests.Jobs.JobApi;
using static VideoProcessor.IntegrationTests.Videos.VideoApi;

namespace VideoProcessor.IntegrationTests.Jobs;

[Collection(AppCollection.Name)]
public sealed class ResizeJobTests(AppFixture app)
{
    /// <summary>Re-encoding can shift the last frame and audio padding a little; well under one second.</summary>
    private const double DurationTolerance = 0.1;

    [Fact]
    public async Task Resize_job_completes_with_the_requested_height_and_proportional_width_in_the_videos_container()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "wide-480p.mp4"); // 854x480
        var source = await app.ProbeAsync(SampleClip("wide-480p.mp4"));

        var submitted = await SubmitResize(client, videoId, height: 360);
        var job = await PollUntilFinished(app, client, submitted.Id);

        job.Status.Should().Be("Completed", job.ErrorMessage);
        var output = job.Output!;
        output.MediaType.Should().Be("Video");
        output.ContentType.Should().Be("video/mp4");
        output.Metadata.Container.Should().Be("mp4");
        output.Metadata.Height.Should().Be(360);
        output.Metadata.Width.Should().Be(640, "854 x 360 / 480 is 640.5, rounded to an even width");
        output.Metadata.VideoCodec.Should().Be("h264");
        output.Metadata.AudioCodec.Should().Be("aac");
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
            probe.Width.Should().Be(640);
            probe.Height.Should().Be(360);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Resize_of_a_rotated_video_keeps_its_upright_aspect_ratio()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        // Stored as 854x480 with a 90° display rotation, as phones record portrait video: it plays as 480x854.
        var videoId = await UploadVideo(client, "portrait-rotated.mp4");

        var submitted = await SubmitResize(client, videoId, height: 720);
        var job = await PollUntilFinished(app, client, submitted.Id);

        job.Status.Should().Be("Completed", job.ErrorMessage);
        job.Output!.Metadata.Height.Should().Be(720);
        job.Output.Metadata.Width.Should().Be(404, "480 x 720 / 854 is 404.7, rounded to an even width");
    }

    [Theory]
    // Stored as 720x480 with 32:27 pixels: it plays at 16:9.
    [InlineData("anamorphic-480p.mp4", 360, 640)]
    // The same with a 90° display rotation: it plays at 9:16.
    [InlineData("anamorphic-rotated.mp4", 480, 270)]
    public async Task Resize_of_a_video_with_non_square_pixels_keeps_its_displayed_aspect_ratio_in_square_pixels(
        string sampleClip, int height, int expectedWidth)
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, sampleClip);

        var submitted = await SubmitResize(client, videoId, height);
        var job = await PollUntilFinished(app, client, submitted.Id);

        job.Status.Should().Be("Completed", job.ErrorMessage);
        job.Output!.Metadata.Width.Should().Be(expectedWidth);
        job.Output.Metadata.Height.Should().Be(height);
        (await OutputFile.StoredFrameAsync(client, job.Id)).Should().Be($"{expectedWidth},{height},1:1");
    }
}
