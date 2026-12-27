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
    /// Copies the upload blob into the videos container, service side, and returns the copy's size. Validate the copy,
    /// not the upload: the upload can still be overwritten through its Upload slot URL.
    /// </summary>
    public async Task<long> CopyUploadToVideosAsync(string blobName, CancellationToken cancellationToken)
    {
        // Within one storage account the copy is authorised by the account credential, so the source needs no SAS.
        var source = Uploads.GetBlobClient(blobName).Uri;
        var target = Videos.GetBlobClient(blobName);

        var copy = await target.StartCopyFromUriAsync(source, cancellationToken: cancellationToken);
        await copy.WaitForCompletionAsync(cancellationToken);

        var properties = await target.GetPropertiesAsync(cancellationToken: cancellationToken);
        return properties.Value.ContentLength;
    }

    public async Task DeleteUploadAsync(string blobName, CancellationToken cancellationToken) =>
        await Uploads.GetBlobClient(blobName).DeleteIfExistsAsync(cancellationToken: cancellationToken);

    /// <summary>Downloads the confirmed Video's file, never the upload, to a local path.</summary>
    public async Task DownloadVideoAsync(string blobName, string path, CancellationToken cancellationToken) =>
        await Videos.GetBlobClient(blobName).DownloadToAsync(path, cancellationToken);

    public async Task DeleteVideoAsync(string blobName, CancellationToken cancellationToken) =>
        await Videos.GetBlobClient(blobName).DeleteIfExistsAsync(cancellationToken: cancellationToken);

    /// <summary>A URL the Api's own tools, such as FFprobe, can only read the one Video blob through, valid until <paramref name="expiresAt"/>.</summary>
    public Uri GetVideoReadUrl(string blobName, DateTimeOffset expiresAt) =>
        Videos.GetBlobClient(blobName).GenerateSasUri(BlobSasPermissions.Read, expiresAt);

    /// <summary>A URL a browser can only read the one Video blob through, valid until <paramref name="expiresAt"/>.</summary>
    public Uri GetVideoDownloadUrl(string blobName, DateTimeOffset expiresAt) =>
        options.Value.ToPublic(Videos.GetBlobClient(blobName).GenerateSasUri(BlobSasPermissions.Read, expiresAt), blobService.Uri);
}
