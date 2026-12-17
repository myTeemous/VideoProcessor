using System.Net;
using System.Net.Http.Json;
using Azure.Storage.Blobs;
using VideoProcessor.IntegrationTests.Harness;
using static VideoProcessor.IntegrationTests.Videos.VideoApi;

namespace VideoProcessor.IntegrationTests.Videos;

/// <summary>What a browser needs to reach Blob Storage through the URLs the Api hands out.</summary>
[Collection(AppCollection.Name)]
public sealed class BrowserAccessTests(AppFixture app)
{
    [Fact]
    public async Task Upload_slot_and_download_urls_use_the_public_blob_endpoint_when_one_is_configured()
    {
        // Another name for the same Azurite, standing in for a host the browser can resolve and the Api cannot.
        var internalEndpoint = app.BlobServiceUri;
        var publicHost = internalEndpoint.Host == "localhost" ? "127.0.0.1" : "localhost";
        var publicEndpoint = new UriBuilder(internalEndpoint) { Host = publicHost }.Uri;
        var client = await app.CreateAuthenticatedClientAsync(
            new Dictionary<string, string?> { ["BlobStorage:PublicEndpoint"] = publicEndpoint.AbsoluteUri });

        var slot = await CreateSlot(client, "with-audio.mp4", new FileInfo(SampleClip("with-audio.mp4")).Length);

        slot.UploadUrl.Host.Should().Be(publicHost);
        slot.UploadUrl.Port.Should().Be(internalEndpoint.Port);
        await new BlobClient(slot.UploadUrl).UploadAsync(SampleClip("with-audio.mp4"));
        await Confirm(client, slot.VideoId);

        var download = (await client.GetFromJsonAsync<DownloadLink>($"/videos/{slot.VideoId}/download"))!;

        download.Url.Host.Should().Be(publicHost);
        var content = await new BlobClient(download.Url).DownloadContentAsync();
        content.Value.Content.ToArray().Should().Equal(await File.ReadAllBytesAsync(SampleClip("with-audio.mp4")));
    }

    [Fact]
    public async Task Upload_slot_url_allows_a_browser_preflight_from_a_configured_frontend_origin()
    {
        const string frontend = "http://frontend.test:3000";
        // Starting this Api instance, in Development, sets the storage account's CORS rules.
        var client = await app.CreateAuthenticatedClientAsync(
            new Dictionary<string, string?> { ["BlobStorage:CorsAllowedOrigins:0"] = frontend });
        var slot = await CreateSlot(client, "holiday.mp4", 1024);

        using var storage = new HttpClient();
        var allowed = await storage.SendAsync(Preflight(slot.UploadUrl, frontend));
        var refused = await storage.SendAsync(Preflight(slot.UploadUrl, "http://elsewhere.test"));

        allowed.StatusCode.Should().Be(HttpStatusCode.OK);
        allowed.Headers.GetValues("Access-Control-Allow-Origin").Should().ContainSingle().Which.Should().Be(frontend);
        refused.Headers.Contains("Access-Control-Allow-Origin").Should().BeFalse();
    }

    /// <summary>The preflight a browser sends before a block upload through @azure/storage-blob.</summary>
    private static HttpRequestMessage Preflight(Uri url, string origin)
    {
        var request = new HttpRequestMessage(HttpMethod.Options, url);
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "PUT");
        request.Headers.Add("Access-Control-Request-Headers", "content-type,x-ms-blob-type,x-ms-client-request-id,x-ms-version");
        return request;
    }

    private sealed record DownloadLink(Uri Url, DateTimeOffset ExpiresAt);
}
