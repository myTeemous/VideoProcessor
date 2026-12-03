using System.Globalization;
using VideoProcessor.Core.Domain;

namespace VideoProcessor.Core.Operations;

/// <summary>
/// Maps an Operation's typed parameters to FFmpeg's argument list. A pure function: apart from the two paths, which the
/// Worker generates, every argument is a constant or is formatted from a typed parameter value, so nothing a User
/// typed ever reaches FFmpeg as text.
/// </summary>
public static class FFmpegArguments
{
    public static IReadOnlyList<string> For(OperationParameters parameters, string inputPath, string outputPath) =>
        parameters switch
        {
            ThumbnailParameters thumbnail =>
            [
                .. Input(inputPath, seekTo: thumbnail.Timestamp),
                "-frames:v", "1",
                "-q:v", "2",
                // Write a single image, not an image sequence.
                "-update", "1",
                "-y", outputPath,
            ],
            _ => throw new ArgumentOutOfRangeException(
                nameof(parameters), parameters.GetType().Name, "No FFmpeg mapping for this Operation."),
        };

    private static string[] Input(string inputPath, TimeSpan? seekTo = null) =>
    [
        "-hide_banner", "-nostdin", "-v", "error",
        // The input is a local file. Allowing only the file protocol stops a crafted input (an HLS playlist, say)
        // from making FFmpeg open URLs or other kinds of resource.
        "-protocol_whitelist", "file",
        .. seekTo is { } timestamp ? ["-ss", Seconds(timestamp)] : Array.Empty<string>(),
        "-i", inputPath,
    ];

    private static string Seconds(TimeSpan value) =>
        value.TotalSeconds.ToString("0.######", CultureInfo.InvariantCulture);
}

/// <summary>What kind of file an Operation produces and how it is stored.</summary>
/// <param name="Extension">The output file's extension, without the dot; FFmpeg picks its muxer from it.</param>
public sealed record OutputFormat(OutputMediaType MediaType, string Extension, string ContentType)
{
    public static OutputFormat For(OperationParameters parameters) => parameters switch
    {
        ThumbnailParameters => new(OutputMediaType.Image, "jpg", "image/jpeg"),
        _ => throw new ArgumentOutOfRangeException(
            nameof(parameters), parameters.GetType().Name, "No output format for this Operation."),
    };
}
