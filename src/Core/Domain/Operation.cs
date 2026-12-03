using System.Text.Json.Serialization;

namespace VideoProcessor.Core.Domain;

/// <summary>One kind of processing a Job can run.</summary>
public enum Operation
{
    ThumbnailExtraction,
}

/// <summary>
/// The typed parameters of one Operation. Stored on the Job as JSON; the discriminator says which shape it is.
/// Every FFmpeg argument derived from a Job comes from these values, never from strings a User supplied.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "$operation")]
[JsonDerivedType(typeof(ThumbnailParameters), nameof(Operation.ThumbnailExtraction))]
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
