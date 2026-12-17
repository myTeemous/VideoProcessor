using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Sas;
using Microsoft.Extensions.Options;

namespace VideoProcessor.Core.Infrastructure.Storage;

/// <summary>Outputs' files, written only by the Worker, and the read-only URLs Users download them through.</summary>
public sealed class OutputStorage(BlobServiceClient blobService, IOptions<BlobStorageOptions> options)
{
    private BlobContainerClient Outputs => blobService.GetBlobContainerClient(options.Value.OutputsContainer);

    public async Task EnsureContainerExistsAsync(CancellationToken cancellationToken) =>
        await Outputs.CreateIfNotExistsAsync(cancellationToken: cancellationToken);

    public async Task UploadAsync(string blobName, string path, string contentType, CancellationToken cancellationToken) =>
        await Outputs.GetBlobClient(blobName).UploadAsync(
            path,
            new BlobUploadOptions { HttpHeaders = new BlobHttpHeaders { ContentType = contentType } },
            cancellationToken);

    public async Task DeleteIfExistsAsync(string blobName, CancellationToken cancellationToken) =>
        await Outputs.GetBlobClient(blobName).DeleteIfExistsAsync(cancellationToken: cancellationToken);

    /// <summary>A URL a browser can only read the one Output blob through, valid until <paramref name="expiresAt"/>.</summary>
    public Uri GetDownloadUrl(string blobName, DateTimeOffset expiresAt) =>
        options.Value.ToPublic(Outputs.GetBlobClient(blobName).GenerateSasUri(BlobSasPermissions.Read, expiresAt), blobService.Uri);
}
