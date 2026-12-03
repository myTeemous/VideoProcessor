namespace VideoProcessor.Core.Domain;

/// <summary>The single file a Completed Job produced. Outputs are not Videos and cannot be processed.</summary>
public sealed class Output
{
    public OutputMediaType MediaType { get; private set; }

    /// <summary>The service-generated name of the Output's blob.</summary>
    public string BlobName { get; private set; } = null!;

    public long Size { get; private set; }

    public string ContentType { get; private set; } = null!;

    /// <summary>What FFprobe found in the file. For an image, only the container, width and height.</summary>
    public MediaMetadata Metadata { get; private set; } = null!;

    private Output()
    {
    }

    public static Output Create(
        OutputMediaType mediaType,
        string blobName,
        long size,
        string contentType,
        MediaMetadata metadata) => new()
        {
            MediaType = mediaType,
            BlobName = blobName,
            Size = size,
            ContentType = contentType,
            // FFprobe reports a still image as a one-frame video stream; its codec, rate and duration mean nothing here.
            Metadata = mediaType == OutputMediaType.Image
            ? new MediaMetadata(metadata.Container, null, metadata.Width, metadata.Height, null, null, null, null)
            : metadata,
        };
}

public enum OutputMediaType
{
    Video,
    Image,
    Audio,
}
