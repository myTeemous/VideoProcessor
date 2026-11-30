using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Web;
using Azure;
using Azure.Storage.Blobs;
using VideoProcessor.IntegrationTests.Harness;
using static VideoProcessor.IntegrationTests.Videos.VideoApi;

namespace VideoProcessor.IntegrationTests.Videos;

[Collection(AppCollection.Name)]
public sealed class DownloadVideoTests(AppFixture app)
{
    [Fact]
    public async Task Download_link_returns_the_original_bytes_through_a_read_only_url_valid_for_15_minutes()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "with-audio.mp4");

        var response = await client.GetAsync($"/videos/{videoId}/download");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var download = (await response.Content.ReadFromJsonAsync<DownloadLink>())!;
        download.ExpiresAt.Should().BeCloseTo(DateTimeOffset.UtcNow.AddMinutes(15), TimeSpan.FromSeconds(30));

        var blob = new BlobClient(download.Url);
        var content = await blob.DownloadContentAsync();
        content.Value.Content.ToArray().Should().Equal(await File.ReadAllBytesAsync(SampleClip("with-audio.mp4")));

        // The link reads the confirmed copy in the videos container, never the upload...
        blob.BlobContainerName.Should().Be("videos");

        // ...and cannot change it.
        var overwrite = async () => await blob.UploadAsync(BinaryData.FromString("tampered"), overwrite: true);
        (await overwrite.Should().ThrowAsync<RequestFailedException>()).Which.Status.Should().Be(403);
    }

    [Fact]
    public async Task Download_link_lifetime_is_configurable()
    {
        var client = await app.CreateAuthenticatedClientAsync(
            new Dictionary<string, string?> { ["Downloads:UrlLifetime"] = "00:02:00" });
        var videoId = await UploadVideo(client, "with-audio.mp4");

        var download = (await client.GetFromJsonAsync<DownloadLink>($"/videos/{videoId}/download"))!;

        download.ExpiresAt.Should().BeCloseTo(DateTimeOffset.UtcNow.AddMinutes(2), TimeSpan.FromSeconds(30));
        var query = HttpUtility.ParseQueryString(download.Url.Query);
        DateTimeOffset.Parse(query["se"]!, CultureInfo.InvariantCulture)
            .Should().BeCloseTo(download.ExpiresAt, TimeSpan.FromSeconds(1), "the SAS itself must expire when stated");
    }

    [Fact]
    public async Task Overwriting_through_the_upload_slot_url_after_confirm_does_not_change_the_video()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var slot = await CreateSlotAndUpload(client, "with-audio.mp4");
        await Confirm(client, slot.VideoId);

        // The Upload slot URL is still valid, and still writes its blob in the uploads container.
        await new BlobClient(slot.UploadUrl).UploadAsync(BinaryData.FromString("not the video any more"), overwrite: true);

        var download = (await client.GetFromJsonAsync<DownloadLink>($"/videos/{slot.VideoId}/download"))!;
        var content = await new BlobClient(download.Url).DownloadContentAsync();
        content.Value.Content.ToArray().Should().Equal(await File.ReadAllBytesAsync(SampleClip("with-audio.mp4")));
    }

    [Fact]
    public async Task Download_link_for_a_video_awaiting_upload_returns_409()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var slot = await CreateSlotAndUpload(client, "with-audio.mp4");

        var response = await client.GetAsync($"/videos/{slot.VideoId}/download");

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Download_link_for_a_rejected_video_returns_409()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "not-a-video.mp4");

        var response = await client.GetAsync($"/videos/{videoId}/download");

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Download_link_for_another_users_video_returns_404()
    {
        var owner = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(owner, "with-audio.mp4");
        var someoneElse = await app.CreateAuthenticatedClientAsync();

        var response = await someoneElse.GetAsync($"/videos/{videoId}/download");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private sealed record DownloadLink(Uri Url, DateTimeOffset ExpiresAt);
}
