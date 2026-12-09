using System.Text.Json.Serialization;

namespace VideoProcessor.Core.Domain;

/// <summary>One kind of processing a Job can run.</summary>
public enum Operation
{
    ThumbnailExtraction,
    Trim,
    Convert,
    Resize,
    AudioExtraction,
    Compress,
}

/// <summary>
/// The typed parameters of one Operation. Stored on the Job as JSON; the discriminator says which shape it is.
/// Every FFmpeg argument derived from a Job comes from these values, never from strings a User supplied.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "$operation")]
[JsonDerivedType(typeof(ThumbnailParameters), nameof(Operation.ThumbnailExtraction))]
[JsonDerivedType(typeof(TrimParameters), nameof(Operation.Trim))]
[JsonDerivedType(typeof(ConvertParameters), nameof(Operation.Convert))]
[JsonDerivedType(typeof(ResizeParameters), nameof(Operation.Resize))]
[JsonDerivedType(typeof(AudioExtractionParameters), nameof(Operation.AudioExtraction))]
[JsonDerivedType(typeof(CompressParameters), nameof(Operation.Compress))]
public abstract record OperationParameters
{
    [JsonIgnore]
    public abstract Operation Operation { get; }
}

/// <summary>Thumbnail extraction: one JPEG frame at <paramref name="Timestamp"/> from the start of the Video.</summary>
public sealed record ThumbnailParameters(TimeSpan Timestamp) : OperationParameters
{
    public override Operation Operation => Operation.ThumbnailExtraction;
}

/// <summary>
/// Trim: the part of the Video from <paramref name="Start"/> to <paramref name="End"/>, cut frame-accurately by
/// re-encoding and written in <paramref name="Container"/>, the Video's own container.
/// </summary>
public sealed record TrimParameters(TimeSpan Start, TimeSpan End, Container Container) : OperationParameters
{
    public override Operation Operation => Operation.Trim;
}

/// <summary>
/// Convert: the whole Video re-encoded into <paramref name="Container"/>, which is mp4 (H.264 and AAC) or webm (VP9 and
/// Opus).
/// </summary>
public sealed record ConvertParameters(Container Container) : OperationParameters
{
    public override Operation Operation => Operation.Convert;
}

/// <summary>
/// Resize: the whole Video scaled to <paramref name="Width"/> by <paramref name="Height"/>, which keep its aspect ratio,
/// and re-encoded in <paramref name="Container"/>, the Video's own container.
/// </summary>
public sealed record ResizeParameters(int Width, int Height, Container Container) : OperationParameters
{
    public override Operation Operation => Operation.Resize;
}

/// <summary>
/// Audio extraction: the Video's first audio stream, without the picture, encoded as MP3 at 192 kbps (LAME lowers the
/// bitrate for audio sampled too slowly to carry it). It takes no parameters; the record exists so the Job's stored
/// JSON names its Operation.
/// </summary>
public sealed record AudioExtractionParameters : OperationParameters
{
    public override Operation Operation => Operation.AudioExtraction;
}

/// <summary>
/// Compress: the whole Video re-encoded as an MP4 with H.264 at constant quality <paramref name="Crf"/> (lower is better
/// quality and a larger file) using x264's <paramref name="Preset"/>, and AAC audio.
/// </summary>
public sealed record CompressParameters(int Crf, EncodingPreset Preset) : OperationParameters
{
    public override Operation Operation => Operation.Compress;
}
