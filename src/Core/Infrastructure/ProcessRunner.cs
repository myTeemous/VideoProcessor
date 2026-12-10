using System.Diagnostics;

namespace VideoProcessor.Core.Infrastructure;

/// <summary>
/// Runs a command-line tool (FFmpeg, FFprobe) as a child process. Arguments are always passed as a list, never as a
/// shell string, so no argument can be split, quoted or interpreted by a shell.
/// </summary>
internal static class ProcessRunner
{
    /// <summary>Runs the tool to completion. Cancelling kills it, with any processes it started.</summary>
    public static async Task<ProcessOutcome> RunAsync(
        string fileName,
        IEnumerable<string> arguments,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Could not start '{fileName}'.");

        var standardOutput = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var standardError = process.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // It exited on its own just before the kill.
            }

            throw;
        }

        return new ProcessOutcome(process.ExitCode, await standardOutput, await standardError);
    }
}

internal sealed record ProcessOutcome(int ExitCode, string StandardOutput, string StandardError);
