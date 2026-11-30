using System.Net;
using System.Net.Http.Json;
using Azure.Storage.Blobs;

namespace VideoProcessor.IntegrationTests.Videos;

/// <summary>Drives the Videos endpoints the way a client would, for tests that need a Video in some state.</summary>
internal static class VideoApi
{
    public static string SampleClip(string name) => Path.Combine(AppContext.BaseDirectory, "SampleClips", name);

    public static async Task<UploadSlot> CreateSlot(HttpClient client, string fileName, long declaredSize)
    {
        var response = await client.PostAsJsonAsync("/videos", new { fileName, size = declaredSize });
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<UploadSlot>())!;
    }

    /// <summary>Creates an Upload slot and uploads the sample clip to it, without confirming.</summary>
    public static async Task<UploadSlot> CreateSlotAndUpload(HttpClient client, string sampleClip, string? fileName = null)
    {
        var path = SampleClip(sampleClip);
        var slot = await CreateSlot(client, fileName ?? sampleClip, new FileInfo(path).Length);

        await new BlobClient(slot.UploadUrl).UploadAsync(path);
        return slot;
    }

    public static async Task Confirm(HttpClient client, Guid videoId)
    {
        var response = await client.PostAsync($"/videos/{videoId}/confirm", null);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    /// <summary>Uploads and confirms the sample clip, returning the Video's id.</summary>
    public static async Task<Guid> UploadVideo(HttpClient client, string sampleClip, string? fileName = null)
    {
        var slot = await CreateSlotAndUpload(client, sampleClip, fileName);
        await Confirm(client, slot.VideoId);
        return slot.VideoId;
    }

    public sealed record UploadSlot(Guid VideoId, Uri UploadUrl, DateTimeOffset ExpiresAt);
}
