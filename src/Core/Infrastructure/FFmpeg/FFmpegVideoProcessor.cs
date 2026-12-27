using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VideoProcessor.Core.Domain;
using VideoProcessor.Core.Infrastructure.FFprobe;
using VideoProcessor.Core.Operations;

namespace VideoProcessor.Core.Infrastructure.FFmpeg;

public sealed class FFmpegOptions
{
    public const string SectionName = "FFmpeg";

    /// <summary>The ffmpeg executable: a name found on PATH, or a full path.</summary>
    public string FFmpegPath { get; set; } = "ffmpeg";

    /// <summary>The ffprobe executable: a name found on PATH, or a full path.</summary>
    public string FFprobePath { get; set; } = "ffprobe";

    /// <summary>How long a probe may run before it is killed. A timeout is a temporary failure, not a verdict on the file.</summary>
    public TimeSpan ProbeTimeout { get; set; } = TimeSpan.FromSeconds(60);
}

/// <summary>
/// Runs FFmpeg tools as child processes. Arguments are always passed as a list, never as a shell string,
/// and every argument is either a constant or a value the application generated.
/// </summary>
internal sealed class FFmpegVideoProcessor(IOptions<FFmpegOptions> options, ILogger<FFmpegVideoProcessor> logger)
    : IVideoProcessor
{
    private static readonly Error Unreadable = Error.Validation("media.unreadable", "The file is not readable media.");

    public async Task<Result<MediaMetadata>> ProbeAsync(string input, CancellationToken cancellationToken)
    {
        string[] arguments =
        [
            "-v", "error",
            // Only the protocols needed to read this input, so a crafted file (an HLS playlist, say)
            // can't make FFprobe open local files or other kinds of URL.
            "-protocol_whitelist", IsHttp(input) ? "http,https,tcp,tls" : "file",
            // Over HTTP that isn't enough: a playlist could still name any host the Api can reach.
            .. IsHttp(input) ? ["-format_whitelist", SelfContainedFormats] : Array.Empty<string>(),
            "-print_format", "json",
            "-show_format",
            "-show_streams",
            input,
        ];

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(options.Value.ProbeTimeout);

        ProcessOutcome outcome;
        try
        {
            outcome = await ProcessRunner.RunAsync(options.Value.FFprobePath, arguments, timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"FFprobe did not finish within {options.Value.ProbeTimeout}.");
        }

        if (outcome.ExitCode != 0)
        {
            // FFprobe echoes the input, which may be a URL carrying a SAS signature.
            var error = outcome.StandardError.Replace(input, "<input>", StringComparison.Ordinal).Trim();

            // Only a file FFprobe could read but not understand, or in a format it may not open, is "not media".
            // Anything else (the URL unreachable, a storage error) is an infrastructure failure, which must not be
            // mistaken for a verdict on the file.
            if (error.Contains(InvalidDataMessage, StringComparison.Ordinal)
                || error.Contains(FormatRefusedMessage, StringComparison.Ordinal))
            {
                logger.LogInformation("FFprobe found no readable media: {Error}", error);
                return Unreadable;
            }

            throw new InvalidOperationException($"FFprobe exited with {outcome.ExitCode}: {Truncate(error)}");
        }

        try
        {
            return FFprobeOutput.Parse(outcome.StandardOutput)?.ToMetadata() is { } metadata ? metadata : Unreadable;
        }
        catch (JsonException e)
        {
            logger.LogWarning(e, "FFprobe printed output that isn't the expected JSON.");
            return Unreadable;
        }
    }

    public async Task<Result<MediaMetadata>> RunOperationAsync(
        OperationParameters parameters,
        string inputPath,
        string outputPath,
        CancellationToken cancellationToken)
    {
        var arguments = FFmpegArguments.For(parameters, inputPath, outputPath);
        var outcome = await ProcessRunner.RunAsync(options.Value.FFmpegPath, arguments, cancellationToken);

        if (outcome.ExitCode != 0)
        {
            // The Worker's paths mean nothing to the User and say where it keeps its files.
            var error = outcome.StandardError
                .Replace(inputPath, "<input>", StringComparison.Ordinal)
                .Replace(outputPath, "<output>", StringComparison.Ordinal)
                .Trim();
            logger.LogInformation("FFmpeg exited with {ExitCode}: {Error}", outcome.ExitCode, error);

            return Error.Validation(
                "ffmpeg.failed",
                error.Length > 0 ? error : $"FFmpeg exited with code {outcome.ExitCode}.");
        }

        // FFmpeg can succeed without writing anything, for example when no frame exists at the requested timestamp.
        if (!File.Exists(outputPath) || new FileInfo(outputPath).Length == 0)
        {
            return Error.Validation("ffmpeg.no_output", "FFmpeg produced no output.");
        }

        var probe = await ProbeAsync(outputPath, cancellationToken);
        return probe.IsSuccess
            ? probe
            : Error.Validation("ffmpeg.unreadable_output", "FFmpeg produced an output that isn't readable media.");
    }

    /// <summary>FFmpeg's text for AVERROR_INVALIDDATA, printed when no demuxer recognises the input.</summary>
    private const string InvalidDataMessage = "Invalid data found when processing input";

    /// <summary>FFmpeg's text for a recognised format that <c>-format_whitelist</c> leaves out.</summary>
    private const string FormatRefusedMessage = "Format not on whitelist";

    /// <summary>
    /// The FFmpeg demuxers an uploaded file may be read with: common containers that hold their streams themselves.
    /// Never add one that opens other files or URLs, such as hls, dash or concat: a User could then make the Api send
    /// requests to hosts of their choosing. Which of these a Video may use is decided at Confirm; an operator who
    /// allows a container not read by one of these has to add its demuxer here too.
    /// </summary>
    private const string SelfContainedFormats = "mov,matroska,avi,flv,mpegts,mpeg,ogg,asf,mxf";

    private static string Truncate(string text) => text.Length <= 1000 ? text : text[..1000] + "…";

    private static bool IsHttp(string input) =>
        input.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
        || input.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
}
