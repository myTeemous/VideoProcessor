namespace VideoProcessor.Core.Domain;

/// <summary>
/// What FFprobe found in a media file. Video fields are null when the file has no video stream
/// (for example an audio Output); audio codec is null when it has no audio stream.
/// </summary>
/// <param name="Container">The container FFprobe detected, normalised to a short name such as mp4, mov, webm, mkv or avi.</param>
/// <param name="Width">The width it displays at in square pixels, upright, which can differ from the stored pixel width.</param>
/// <param name="Height">The height it displays at, upright.</param>
public sealed record MediaMetadata(
    string Container,
    TimeSpan? Duration,
    int? Width,
    int? Height,
    string? VideoCodec,
    string? AudioCodec,
    long? Bitrate,
    double? FrameRate)
{
    /// <summary>
    /// The most a pixel is believed to be stretched, either way. Real video stays near 2:1; a file claiming more is
    /// treated as having square pixels, since the claim could make a small frame too large to encode.
    /// </summary>
    public const int MaxPixelStretch = 4;

    public bool HasVideo => VideoCodec is not null;

    public bool HasAudio => AudioCodec is not null;
}
