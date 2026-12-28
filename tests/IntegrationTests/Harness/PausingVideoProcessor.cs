using System.Threading.Channels;
using VideoProcessor.Core.Domain;
using VideoProcessor.Core.Infrastructure;

namespace VideoProcessor.IntegrationTests.Harness;

/// <summary>
/// Probes with the real FFprobe, then holds each result back until the test releases it, so a test can decide how
/// overlapping Confirms interleave.
/// </summary>
public sealed class PausingVideoProcessor(IVideoProcessor inner) : IVideoProcessor
{
    private readonly Channel<TaskCompletionSource> _paused = Channel.CreateUnbounded<TaskCompletionSource>();

    /// <summary>Waits for the next probe to finish reading its file; completing the returned source releases it.</summary>
    public async Task<TaskCompletionSource> NextPausedProbeAsync() =>
        await _paused.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(30));

    public async Task<Result<MediaMetadata>> ProbeAsync(string input, CancellationToken cancellationToken)
    {
        var result = await inner.ProbeAsync(input, cancellationToken);

        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await _paused.Writer.WriteAsync(release, cancellationToken);
        await release.Task.WaitAsync(cancellationToken);
        return result;
    }

    public Task<Result<MediaMetadata>> RunOperationAsync(
        OperationParameters parameters,
        string inputPath,
        string outputPath,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException("The Api doesn't run Operations.");
}
