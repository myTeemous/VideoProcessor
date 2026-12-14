using System.Net;
using System.Net.Http.Json;
using Azure.Storage.Blobs;
using VideoProcessor.IntegrationTests.Harness;
using static VideoProcessor.IntegrationTests.Videos.VideoApi;

namespace VideoProcessor.IntegrationTests.Videos;

/// <summary>The Worker's periodic sweep of Videos whose Upload slot was issued but never confirmed.</summary>
[Collection(AppCollection.Name)]
public sealed class CleanupSweepTests(AppFixture app)
{
    private static readonly TimeSpan Cutoff = AppFixture.CleanupCutoff;

    [Fact]
    public async Task Old_awaiting_upload_video_with_a_partial_blob_is_deleted_from_storage_and_database_and_a_recent_one_remains()
    {
        var client = await app.CreateAuthenticatedClientAsync();

        // Partly uploaded, and a Confirm that failed after copying it into the videos container (ADR-0005).
        var old = await CreateSlot(client, "old.mp4", declaredSize: 1024);
        await new BlobClient(old.UploadUrl).UploadAsync(BinaryData.FromString("partial upload"));
        await app.ReplaceVideoFileAsync(old.VideoId, BinaryData.FromString("partial copy"));
        var oldBlobName = await app.GetBlobNameAsync(old.VideoId);
        await app.BackdateVideoAsync(old.VideoId, app.Time.GetUtcNow() - Cutoff - TimeSpan.FromMinutes(1));

        var recent = await CreateSlotAndUpload(client, "with-audio.mp4");
        var recentBlobName = await app.GetBlobNameAsync(recent.VideoId);
        await app.BackdateVideoAsync(recent.VideoId, app.Time.GetUtcNow() - TimeSpan.FromHours(1));

        await PollUntilDeleted(client, old.VideoId);

        // The sweep deletes the row first, then the upload and its copy.
        await PollUntil(
            async () => await app.GetBlobsExistAsync(oldBlobName) == (false, false),
            $"Blob {oldBlobName} is still in storage.");

        (await client.GetAsync($"/videos/{recent.VideoId}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await app.GetBlobsExistAsync(recentBlobName)).Upload.Should().BeTrue();
    }

    [Fact]
    public async Task Old_ready_and_rejected_videos_are_left_alone()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var longAgo = app.Time.GetUtcNow() - Cutoff - TimeSpan.FromDays(7);

        var ready = await UploadVideo(client, "with-audio.mp4");
        await app.BackdateVideoAsync(ready, longAgo);

        var rejected = await CreateSlotAndUpload(client, "not-a-video.mp4");
        await Confirm(client, rejected.VideoId);
        await app.BackdateVideoAsync(rejected.VideoId, longAgo);

        // Its deletion shows that a sweep ran after the others were backdated.
        var unconfirmed = await CreateSlot(client, "never-uploaded.mp4", declaredSize: 1024);
        await app.BackdateVideoAsync(unconfirmed.VideoId, longAgo);
        await PollUntilDeleted(client, unconfirmed.VideoId);

        var readyBody = (await client.GetFromJsonAsync<StatusBody>($"/videos/{ready}"))!;
        readyBody.Status.Should().Be("Ready");
        (await app.GetBlobsExistAsync(await app.GetBlobNameAsync(ready))).Video.Should().BeTrue();

        var rejectedBody = (await client.GetFromJsonAsync<StatusBody>($"/videos/{rejected.VideoId}"))!;
        rejectedBody.Status.Should().Be("Rejected");
    }

    private Task PollUntilDeleted(HttpClient client, Guid videoId) =>
        PollUntil(
            async () => (await client.GetAsync($"/videos/{videoId}")).StatusCode == HttpStatusCode.NotFound,
            $"Video {videoId} was not swept.");

    /// <summary>
    /// Polls until <paramref name="done"/> holds. Each round advances the Worker's fake clock past the sweep interval,
    /// so the Worker sweeps again.
    /// </summary>
    private async Task PollUntil(Func<Task<bool>> done, string timeoutMessage)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!await done())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException(timeoutMessage);
            }

            app.Time.Advance(AppFixture.CleanupInterval);
            await Task.Delay(TimeSpan.FromMilliseconds(200));
        }
    }

    private sealed record StatusBody(string Status);
}
