using System.Text.Json.Serialization;

namespace VideoProcessor.Core.Domain;

/// <summary>One kind of processing a Job can run.</summary>
public enum Operation
{
    ThumbnailExtraction,
    Trim,
}

/// <summary>
/// The typed parameters of one Operation. Stored on the Job as JSON; the discriminator says which shape it is.
/// Every FFmpeg argument derived from a Job comes from these values, never from strings a User supplied.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "$operation")]
[JsonDerivedType(typeof(ThumbnailParameters), nameof(Operation.ThumbnailExtraction))]
[JsonDerivedType(typeof(TrimParameters), nameof(Operation.Trim))]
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
