using VideoProcessor.Core.Domain;

namespace VideoProcessor.Api.Features.Videos;

/// <summary>A Video's metadata as the API shows it. Shared because every slice that returns a Video shows the same shape.</summary>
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
