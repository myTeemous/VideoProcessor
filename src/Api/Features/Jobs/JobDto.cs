using System.Text.Json.Serialization;
using VideoProcessor.Api.Common;
using VideoProcessor.Core.Domain;

namespace VideoProcessor.Api.Features.Jobs;

/// <summary>
/// A Job as the API shows it. Shared because every processing endpoint returns the Job it created, in the same shape
/// that getting the Job returns.
/// </summary>
public sealed record JobDto(
    Guid Id,
    Guid VideoId,
    Operation Operation,
    JobParametersDto Parameters,
    JobStatus Status,
    string? ErrorMessage,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt,
    OutputDto? Output)
{
    public static JobDto From(Job job) => new(
        job.Id,
        job.VideoId,
        job.Operation,
        JobParametersDto.From(job.Parameters),
        job.Status,
        job.ErrorMessage,
        job.CreatedAt,
        job.StartedAt,
        job.CompletedAt,
        job.Output is { } output ? OutputDto.From(output) : null);
}

/// <summary>An Operation's parameters; <c>operation</c> says which shape the rest of the object has.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "operation")]
[JsonDerivedType(typeof(ThumbnailParametersDto), nameof(Operation.ThumbnailExtraction))]
[JsonDerivedType(typeof(TrimParametersDto), nameof(Operation.Trim))]
[JsonDerivedType(typeof(ConvertParametersDto), nameof(Operation.Convert))]
[JsonDerivedType(typeof(ResizeParametersDto), nameof(Operation.Resize))]
[JsonDerivedType(typeof(AudioExtractionParametersDto), nameof(Operation.AudioExtraction))]
[JsonDerivedType(typeof(CompressParametersDto), nameof(Operation.Compress))]
public abstract record JobParametersDto
{
    public static JobParametersDto From(OperationParameters parameters) => parameters switch
    {
        ThumbnailParameters thumbnail => new ThumbnailParametersDto(thumbnail.Timestamp.TotalSeconds),
        TrimParameters trim => new TrimParametersDto(trim.Start.TotalSeconds, trim.End.TotalSeconds),
        ConvertParameters convert => new ConvertParametersDto(convert.Container.ToString().ToLowerInvariant()),
        ResizeParameters resize => new ResizeParametersDto(resize.Width, resize.Height),
        AudioExtractionParameters => new AudioExtractionParametersDto(),
        CompressParameters compress =>
            new CompressParametersDto(compress.Crf, compress.Preset.ToString().ToLowerInvariant()),
        _ => throw new ArgumentOutOfRangeException(
            nameof(parameters), parameters.GetType().Name, "No DTO for this Operation's parameters."),
    };
}

public sealed record ThumbnailParametersDto(double TimestampSeconds) : JobParametersDto;

/// <summary>Trim's parameters. The container isn't shown: it is always the Video's own.</summary>
public sealed record TrimParametersDto(double StartSeconds, double EndSeconds) : JobParametersDto;

/// <summary>Convert's parameters: the target container, named as the request names it (<c>mp4</c> or <c>webm</c>).</summary>
public sealed record ConvertParametersDto(string Container) : JobParametersDto;

/// <summary>
/// Resize's parameters: the Output's width and height. The container isn't shown: it is always the Video's own.
/// </summary>
public sealed record ResizeParametersDto(int Width, int Height) : JobParametersDto;

/// <summary>
/// Audio extraction has no parameters: the Output is always the first audio stream as an MP3 at 192 kbps, or lower
/// when the audio is sampled too slowly to carry it.
/// </summary>
public sealed record AudioExtractionParametersDto : JobParametersDto;

/// <summary>
/// Compress's parameters: the CRF and the x264 preset, as its lowercase x264 name (<c>ultrafast</c> to
/// <c>veryslow</c>) whatever case the request used. The Output is always an MP4.
/// </summary>
public sealed record CompressParametersDto(int Crf, string Preset) : JobParametersDto;

/// <summary>The file a Completed Job produced. An image's metadata has only its container, width and height.</summary>
public sealed record OutputDto(OutputMediaType MediaType, long Size, string ContentType, MediaMetadataDto Metadata)
{
    public static OutputDto From(Output output) =>
        new(output.MediaType, output.Size, output.ContentType, MediaMetadataDto.From(output.Metadata)!);
}
