using System.Security.Cryptography;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Sas;
using Microsoft.Extensions.Options;

namespace VideoProcessor.Core.Infrastructure.Storage;

public sealed class BlobStorageOptions
{
    public const string SectionName = "BlobStorage";

    /// <summary>Where Users upload through Upload slots. Blobs here are untrusted and short-lived.</summary>
    public string UploadsContainer { get; set; } = "uploads";

    /// <summary>Where confirmed Videos' files live. No Upload slot URL can write here.</summary>
    public string VideosContainer { get; set; } = "videos";

    /// <summary>Where the Worker stores Outputs.</summary>
    public string OutputsContainer { get; set; } = "outputs";

    /// <summary>
    /// The blob endpoint browsers reach, such as <c>http://localhost:10000/devstoreaccount1</c>, when it differs from
    /// the connection string's: under docker-compose the Api reaches Azurite as <c>azurite</c>, which a browser on the
    /// host cannot resolve. Upload slot and download URLs are issued on this endpoint; the Api's own reads are not.
    /// </summary>
    public Uri? PublicEndpoint { get; set; }

    /// <summary>
    /// Development only: the frontend origins the storage account's CORS rules let upload through Upload slot URLs.
    /// Outside Development CORS is provisioned with the storage account.
    /// </summary>
    public string[] CorsAllowedOrigins { get; set; } = [];

    /// <summary><paramref name="url"/>, a URL on <paramref name="serviceUri"/>, as a browser should be given it.</summary>
    internal Uri ToPublic(Uri url, Uri serviceUri)
    {
        if (PublicEndpoint is null)
        {
            return url;
        }

        var service = serviceUri.AbsoluteUri.TrimEnd('/');
        var absolute = url.AbsoluteUri;
        if (!absolute.StartsWith(service + "/", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"'{url}' is not on the blob endpoint '{serviceUri}'.");
        }

        // A SAS signs the account, container and blob names, not the host, so it stays valid on another endpoint.
        return new Uri(PublicEndpoint.AbsoluteUri.TrimEnd('/') + absolute[service.Length..]);
    }
}

/// <summary>
/// Videos' files and the SAS URLs that grant access to single blobs. A Video's file is uploaded to the uploads
/// container and copied into the videos container at Confirm, so the Upload slot URL, which stays valid for a while,
/// can never change a file after it was validated (ADR-0005).
/// </summary>
public sealed class VideoStorage(BlobServiceClient blobService, IOptions<BlobStorageOptions> options)
{
    private BlobContainerClient Uploads => blobService.GetBlobContainerClient(options.Value.UploadsContainer);

    private BlobContainerClient Videos => blobService.GetBlobContainerClient(options.Value.VideosContainer);

    public async Task EnsureContainersExistAsync(CancellationToken cancellationToken)
    {
        await Uploads.CreateIfNotExistsAsync(cancellationToken: cancellationToken);
        await Videos.CreateIfNotExistsAsync(cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Lets browsers on <see cref="BlobStorageOptions.CorsAllowedOrigins"/> upload in blocks through Upload slot URLs and
    /// fetch through download URLs. Replaces the storage account's CORS rules; does nothing when no origins are configured.
    /// </summary>
    public async Task AllowBrowserAccessAsync(CancellationToken cancellationToken)
    {
        if (options.Value.CorsAllowedOrigins.Length == 0)
        {
            return;
        }

        var properties = (await blobService.GetPropertiesAsync(cancellationToken)).Value;
        properties.Cors =
        [
            new BlobCorsRule
            {
                AllowedOrigins = string.Join(',', options.Value.CorsAllowedOrigins),
                AllowedMethods = "GET,HEAD,PUT,OPTIONS",
                AllowedHeaders = "*",
                ExposedHeaders = "*",
                MaxAgeInSeconds = 3600,
            },
        ];
        await blobService.SetPropertiesAsync(properties, cancellationToken);
    }

    /// <summary>A URL that can create and write the one upload blob and nothing else: it cannot read, list or delete.</summary>
    public Uri GetUploadUrl(string blobName, DateTimeOffset expiresAt) =>
        options.Value.ToPublic(
            Uploads.GetBlobClient(blobName).GenerateSasUri(BlobSasPermissions.Create | BlobSasPermissions.Write, expiresAt),
            blobService.Uri);

    /// <summary>
    /// A new name for one Confirm's copy of an upload. Every Confirm copies to a name of its own, so overlapping ones
    /// can't overwrite the file another has validated. It starts with the upload's name, so every copy can be found.
    /// </summary>
    public static string NewCopyName(string uploadName) => $"{uploadName}-{RandomNumberGenerator.GetHexString(16, lowercase: true)}";

    /// <summary>The upload's name, from either its own name or the name of a copy of it.</summary>
    private static string UploadName(string blobName) => blobName.Split('-')[0];

    /// <summary>The upload blob's size in bytes, or null when nothing has been uploaded.</summary>
    public async Task<long?> GetUploadSizeAsync(string blobName, CancellationToken cancellationToken)
    {
        try
        {
            var properties = await Uploads.GetBlobClient(blobName).GetPropertiesAsync(cancellationToken: cancellationToken);
            return properties.Value.ContentLength;
        }
        catch (RequestFailedException e) when (e.Status == 404)
        {
            return null;
        }
    }

    /// <summary>
    /// Copies the upload blob into the videos container as <paramref name="copyName"/>, service side, and returns the
    /// copy's size. Validate the copy,
    /// not the upload: the upload can still be overwritten through its Upload slot URL.
    /// </summary>
    public async Task<long> CopyUploadToVideosAsync(string uploadName, string copyName, CancellationToken cancellationToken)
    {
        // Within one storage account the copy is authorised by the account credential, so the source needs no SAS.
        var source = Uploads.GetBlobClient(uploadName).Uri;
        var target = Videos.GetBlobClient(copyName);

        var copy = await target.StartCopyFromUriAsync(source, cancellationToken: cancellationToken);
        await copy.WaitForCompletionAsync(cancellationToken);

        var properties = await target.GetPropertiesAsync(cancellationToken: cancellationToken);
        return properties.Value.ContentLength;
    }

    /// <summary>Deletes the Video's upload, given the Video's blob name before or after Confirm.</summary>
    public async Task DeleteUploadAsync(string blobName, CancellationToken cancellationToken) =>
        await Uploads.GetBlobClient(UploadName(blobName)).DeleteIfExistsAsync(cancellationToken: cancellationToken);

    /// <summary>Downloads the confirmed Video's file, never the upload, to a local path.</summary>
    public async Task DownloadVideoAsync(string blobName, string path, CancellationToken cancellationToken) =>
        await Videos.GetBlobClient(blobName).DownloadToAsync(path, cancellationToken);

    /// <summary>Deletes one Confirm's copy and no other, stopping it first if it is still being written.</summary>
    public async Task DeleteCopyAsync(string copyName, CancellationToken cancellationToken)
    {
        var copy = Videos.GetBlobClient(copyName);
        try
        {
            await copy.DeleteIfExistsAsync(cancellationToken: cancellationToken);
        }
        catch (RequestFailedException e) when (e.ErrorCode == BlobErrorCode.PendingCopyOperation)
        {
            // The copy runs in the storage service, so a Confirm that stopped waiting for it didn't stop it.
            var properties = await copy.GetPropertiesAsync(cancellationToken: cancellationToken);
            if (properties.Value.CopyStatus == CopyStatus.Pending)
            {
                await copy.AbortCopyFromUriAsync(properties.Value.CopyId, cancellationToken: cancellationToken);
            }

            await copy.DeleteIfExistsAsync(cancellationToken: cancellationToken);
        }
    }

    /// <summary>
    /// Deletes every file the Video has in the videos container, given its blob name before or after Confirm: its own
    /// and any copy a failed Confirm left. Only for a Video that is itself deleted.
    /// </summary>
    public Task DeleteAllCopiesAsync(string blobName, CancellationToken cancellationToken) =>
        DeleteCopiesAsync(blobName, keep: null, cancellationToken);

    /// <summary>
    /// Deletes every copy of a Video's upload except <paramref name="keep"/>. Every copy is tried; if any deletion
    /// failed, throws at the end, naming the copies left behind.
    /// </summary>
    public async Task DeleteCopiesAsync(string blobName, string? keep, CancellationToken cancellationToken)
    {
        var left = new List<string>();
        var failures = new List<Exception>();
        await foreach (var copy in Videos.GetBlobsAsync(
            BlobTraits.None, BlobStates.None, UploadName(blobName), cancellationToken))
        {
            if (copy.Name == keep)
            {
                continue;
            }

            try
            {
                await DeleteCopyAsync(copy.Name, cancellationToken);
            }
            catch (Exception e)
            {
                left.Add(copy.Name);
                failures.Add(e);
            }
        }

        if (failures.Count > 0)
        {
            throw new AggregateException($"Could not delete {string.Join(", ", left)}.", failures);
        }
    }

    /// <summary>A URL the Api's own tools, such as FFprobe, can only read the one Video blob through, valid until <paramref name="expiresAt"/>.</summary>
    public Uri GetVideoReadUrl(string blobName, DateTimeOffset expiresAt) =>
        Videos.GetBlobClient(blobName).GenerateSasUri(BlobSasPermissions.Read, expiresAt);

    /// <summary>A URL a browser can only read the one Video blob through, valid until <paramref name="expiresAt"/>.</summary>
    public Uri GetVideoDownloadUrl(string blobName, DateTimeOffset expiresAt) =>
        options.Value.ToPublic(Videos.GetBlobClient(blobName).GenerateSasUri(BlobSasPermissions.Read, expiresAt), blobService.Uri);
}
