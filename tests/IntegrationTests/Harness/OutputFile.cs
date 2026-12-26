using System.Diagnostics;
using System.Net.Http.Json;
using Azure.Storage.Blobs;
using static VideoProcessor.IntegrationTests.Jobs.JobApi;

namespace VideoProcessor.IntegrationTests.Harness;

/// <summary>Looks at an Output's file as stored, which its metadata, reporting how it displays, doesn't show.</summary>
internal static class OutputFile
{
    /// <summary>Downloads the Job's Output and returns its stored size and pixel aspect ratio, such as "640,360,1:1".</summary>
    public static async Task<string> StoredFrameAsync(HttpClient client, Guid jobId)
    {
        var download = (await client.GetFromJsonAsync<DownloadLink>($"/jobs/{jobId}/output/download"))!;
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}");
        try
        {
            await new BlobClient(download.Url).DownloadToAsync(path);

            using var ffprobe = Process.Start(new ProcessStartInfo(
                "ffprobe",
                [
                    "-v", "error", "-select_streams", "v:0",
                    "-show_entries", "stream=width,height,sample_aspect_ratio", "-of", "csv=p=0", path,
                ])
            {
                RedirectStandardOutput = true,
            })!;
            var frame = await ffprobe.StandardOutput.ReadToEndAsync();
            await ffprobe.WaitForExitAsync();
            return frame.Trim();
        }
        finally
        {
            File.Delete(path);
        }
    }
}
