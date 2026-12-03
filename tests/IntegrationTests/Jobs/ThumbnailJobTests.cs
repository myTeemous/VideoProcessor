using System.Net;
using System.Net.Http.Json;
using Azure.Storage.Blobs;
using VideoProcessor.IntegrationTests.Harness;
using static VideoProcessor.IntegrationTests.Jobs.JobApi;
using static VideoProcessor.IntegrationTests.Videos.VideoApi;

namespace VideoProcessor.IntegrationTests.Jobs;

[Collection(AppCollection.Name)]
public sealed class ThumbnailJobTests(AppFixture app)
{
    [Fact]
    public async Task Thumbnail_job_completes_with_a_jpeg_output_of_the_videos_dimensions()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "with-audio.mp4");

        var submitted = await SubmitThumbnail(client, videoId, timestampSeconds: 1.0);

        submitted.Status.Should().Be("Pending");
        submitted.VideoId.Should().Be(videoId);
        submitted.Operation.Should().Be("ThumbnailExtraction");
        submitted.Parameters.TimestampSeconds.Should().Be(1.0);
        submitted.Output.Should().BeNull();

        var job = await PollUntilFinished(app, client, submitted.Id);

        job.Status.Should().Be("Completed", job.ErrorMessage);
        job.ErrorMessage.Should().BeNull();
        job.StartedAt.Should().NotBeNull();
        job.CompletedAt.Should().NotBeNull();
        var output = job.Output!;
        output.MediaType.Should().Be("Image");
        output.ContentType.Should().Be("image/jpeg");
        output.Size.Should().BePositive();
        output.Metadata.Width.Should().Be(320);
        output.Metadata.Height.Should().Be(240);
        app.JobWorkingDirectoryExists(job.Id).Should().BeFalse("the working directory is deleted after every Job");

        var download = (await client.GetFromJsonAsync<DownloadLink>($"/jobs/{job.Id}/output/download"))!;
        download.ExpiresAt.Should().BeCloseTo(DateTimeOffset.UtcNow.AddMinutes(15), TimeSpan.FromSeconds(30));
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.jpg");
        try
        {
            await new BlobClient(download.Url).DownloadToAsync(path);
            new FileInfo(path).Length.Should().Be(output.Size);

            var probe = await app.ProbeAsync(path);
            probe.VideoCodec.Should().Be("mjpeg");
            probe.Width.Should().Be(320);
            probe.Height.Should().Be(240);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Thumbnail_job_whose_ffmpeg_run_fails_ends_failed_with_a_short_message_and_no_output()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "with-audio.mp4");
        await app.ReplaceVideoFileAsync(videoId, BinaryData.FromString("these bytes are not a video any more"));

        var submitted = await SubmitThumbnail(client, videoId, timestampSeconds: 1.0);
        var job = await PollUntilFinished(app, client, submitted.Id);

        job.Status.Should().Be("Failed");
        job.ErrorMessage.Should().Contain("Invalid data found when processing input");
        job.ErrorMessage!.Length.Should().BeLessThanOrEqualTo(500);
        job.ErrorMessage.Should().NotContain(Path.GetTempPath(), "the Worker's paths are not the User's business");
        job.CompletedAt.Should().NotBeNull();
        job.Output.Should().BeNull();
        app.JobWorkingDirectoryExists(job.Id).Should().BeFalse("the working directory is deleted after every Job");

        var download = await client.GetAsync($"/jobs/{job.Id}/output/download");
        download.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }
}
