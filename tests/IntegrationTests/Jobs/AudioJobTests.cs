using System.Net.Http.Json;
using Azure.Storage.Blobs;
using VideoProcessor.IntegrationTests.Harness;
using static VideoProcessor.IntegrationTests.Jobs.JobApi;
using static VideoProcessor.IntegrationTests.Videos.VideoApi;

namespace VideoProcessor.IntegrationTests.Jobs;

[Collection(AppCollection.Name)]
public sealed class AudioJobTests(AppFixture app)
{
    /// <summary>MP3 frames and encoder padding can shift the length a little; well under one second.</summary>
    private const double DurationTolerance = 0.15;

    [Theory]
    [InlineData("with-audio.mp4")]
    [InlineData("clip.webm")]
    public async Task Audio_job_completes_with_an_mp3_of_the_videos_audio_and_no_picture(string sampleClip)
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, sampleClip);
        var source = await app.ProbeAsync(SampleClip(sampleClip));

        var submitted = await SubmitAudio(client, videoId);
        var job = await PollUntilFinished(app, client, submitted.Id);

        job.Status.Should().Be("Completed", job.ErrorMessage);
        var output = job.Output!;
        output.MediaType.Should().Be("Audio");
        output.ContentType.Should().Be("audio/mpeg");
        output.Metadata.Container.Should().Be("mp3");
        output.Metadata.AudioCodec.Should().Be("mp3");
        output.Metadata.HasAudio.Should().BeTrue();
        output.Metadata.VideoCodec.Should().BeNull();
        output.Metadata.Width.Should().BeNull();
        output.Metadata.Height.Should().BeNull();
        output.Metadata.FrameRate.Should().BeNull();
        output.Metadata.DurationSeconds.Should().BeApproximately(source.Duration!.Value.TotalSeconds, DurationTolerance);
        // The container bitrate includes the ID3 tag and LAME header, a few percent on a two-second clip.
        output.Metadata.Bitrate.Should().BeInRange(180_000, 210_000, "the MP3 is encoded at 192 kbps");
        app.JobWorkingDirectoryExists(job.Id).Should().BeFalse("the working directory is deleted after every Job");

        var download = (await client.GetFromJsonAsync<DownloadLink>($"/jobs/{job.Id}/output/download"))!;
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.mp3");
        try
        {
            await new BlobClient(download.Url).DownloadToAsync(path);

            var probe = await app.ProbeAsync(path);
            probe.Container.Should().Be("mp3");
            probe.AudioCodec.Should().Be("mp3");
            probe.HasVideo.Should().BeFalse();
        }
        finally
        {
            File.Delete(path);
        }
    }
}
