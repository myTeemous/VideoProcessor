using VideoProcessor.Core.Domain;

namespace VideoProcessor.Api.Common;

/// <summary>Media metadata as the API shows it, for Videos and Outputs alike.</summary>
public sealed record MediaMetadataDto(
    string Container,
    double? DurationSeconds,
    int? Width,
    int? Height,
    string? VideoCodec,
    string? AudioCodec,
    long? Bitrate,
    double? FrameRate,
    bool HasAudio)
{
    public static MediaMetadataDto? From(MediaMetadata? metadata) => metadata is { } m
        ? new MediaMetadataDto(
            m.Container,
            m.Duration?.TotalSeconds,
            m.Width,
            m.Height,
            m.VideoCodec,
            m.AudioCodec,
            m.Bitrate,
            m.FrameRate,
            m.HasAudio)
        : null;
}
