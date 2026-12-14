using System.Net;
using System.Net.Http.Json;
using Azure.Storage.Blobs;
using VideoProcessor.Core.Domain;
using VideoProcessor.IntegrationTests.Harness;
using static VideoProcessor.IntegrationTests.Jobs.JobApi;
using static VideoProcessor.IntegrationTests.Videos.VideoApi;

namespace VideoProcessor.IntegrationTests.Videos;

[Collection(AppCollection.Name)]
public sealed class DeleteVideoTests(AppFixture app)
{
    [Fact]
    public async Task Deleting_a_video_removes_it_its_jobs_and_outputs_and_all_their_files()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "with-audio.mp4");
        var blobName = await app.GetBlobNameAsync(videoId);
        var submitted = await SubmitThumbnail(client, videoId, timestampSeconds: 1.0);
        var job = await PollUntilFinished(app, client, submitted.Id);
        job.Status.Should().Be("Completed", job.ErrorMessage);

        var videoFile = new BlobClient((await client.GetFromJsonAsync<DownloadLink>($"/videos/{videoId}/download"))!.Url);
        var outputFile = new BlobClient((await client.GetFromJsonAsync<DownloadLink>($"/jobs/{job.Id}/output/download"))!.Url);

        var response = await client.DeleteAsync($"/videos/{videoId}");

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.GetAsync($"/videos/{videoId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.GetAsync($"/jobs/{job.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await videoFile.ExistsAsync()).Value.Should().BeFalse("the Video's file is deleted with it");
        (await outputFile.ExistsAsync()).Value.Should().BeFalse("its Outputs' files are deleted with it");
        (await app.GetBlobsExistAsync(blobName)).Should().Be((false, false));
    }

    [Fact]
    public async Task Deleting_a_video_with_a_processing_job_returns_409_and_keeps_everything()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "with-audio.mp4");
        var blobName = await app.GetBlobNameAsync(videoId);

        // A Worker is running it: its lease is far from running out on the Worker's clock.
        var jobId = await app.InsertProcessingJobAsync(
            videoId,
            new ThumbnailParameters(TimeSpan.FromSeconds(1)),
            attemptCount: 1,
            leaseExpiresAt: app.Time.GetUtcNow().AddDays(1));

        var response = await client.DeleteAsync($"/videos/{videoId}");

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await client.GetAsync($"/videos/{videoId}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await GetJob(client, jobId)).Status.Should().Be("Processing");
        (await app.GetBlobsExistAsync(blobName)).Video.Should().BeTrue();
    }

    [Fact]
    public async Task Deleting_a_video_with_a_pending_job_deletes_the_job_and_it_is_never_processed()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "with-audio.mp4");

        // The Worker is idle until its clock moves, so the Job stays Pending until the Video is deleted.
        var submitted = await SubmitThumbnail(client, videoId, timestampSeconds: 1.0);
        submitted.Status.Should().Be("Pending");

        var response = await client.DeleteAsync($"/videos/{videoId}");

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        for (var i = 0; i < 5; i++)
        {
            app.Time.Advance(AppFixture.WorkerPollInterval);
            await Task.Delay(TimeSpan.FromMilliseconds(200));
        }

        (await client.GetAsync($"/jobs/{submitted.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.GetFromJsonAsync<JobPage>("/jobs"))!.TotalCount.Should().Be(0);
        app.JobWorkingDirectoryExists(submitted.Id).Should().BeFalse("no Worker ever ran the Job");
    }

    [Fact]
    public async Task Deleting_a_video_awaiting_upload_removes_its_upload_and_any_partial_copy()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var slot = await CreateSlotAndUpload(client, "with-audio.mp4");

        // What a Confirm that failed after copying leaves behind (ADR-0005).
        await app.ReplaceVideoFileAsync(slot.VideoId, BinaryData.FromString("partial copy"));
        var blobName = await app.GetBlobNameAsync(slot.VideoId);

        var response = await client.DeleteAsync($"/videos/{slot.VideoId}");

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.GetAsync($"/videos/{slot.VideoId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await app.GetBlobsExistAsync(blobName)).Should().Be((false, false));
    }

    [Fact]
    public async Task Deleting_another_users_video_returns_404_and_keeps_it()
    {
        var owner = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(owner, "with-audio.mp4");
        var other = await app.CreateAuthenticatedClientAsync();

        var response = await other.DeleteAsync($"/videos/{videoId}");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await owner.GetAsync($"/videos/{videoId}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await app.GetBlobsExistAsync(await app.GetBlobNameAsync(videoId))).Video.Should().BeTrue();
    }

    [Fact]
    public async Task Deleting_a_video_requires_authentication()
    {
        var response = await app.CreateClient().DeleteAsync($"/videos/{Guid.NewGuid()}");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private sealed record JobPage(int TotalCount);
}
