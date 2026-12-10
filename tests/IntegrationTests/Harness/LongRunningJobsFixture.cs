using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using VideoProcessor.Core.Domain;
using VideoProcessor.Core.Infrastructure;

namespace VideoProcessor.IntegrationTests.Harness;

/// <summary>
/// An <see cref="AppFixture"/> whose Worker runs every Operation until it is cancelled, so tests can watch a Job
/// that is still running while they move the Worker's clock. Real FFmpeg on the sample clips finishes too quickly.
/// </summary>
public sealed class LongRunningJobsFixture : AppFixture
{
    /// <summary>Shorter than the 2-hour default so a test reaches it in a few clock steps.</summary>
    public static readonly TimeSpan MaxRunTime = TimeSpan.FromMinutes(30);

    public static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(5);

    public NeverFinishingVideoProcessor Processor { get; } = new();

    protected override IReadOnlyDictionary<string, string?> WorkerSettings { get; } = new Dictionary<string, string?>
    {
        ["Worker:MaxRunTime"] = MaxRunTime.ToString(),
        ["Worker:LeaseDuration"] = LeaseDuration.ToString(),
    };

    protected override void ConfigureWorkerServices(IServiceCollection services) =>
        services.Replace(ServiceDescriptor.Singleton<IVideoProcessor>(Processor));
}

[CollectionDefinition(Name)]
public sealed class LongRunningJobsCollection : ICollectionFixture<LongRunningJobsFixture>
{
    public const string Name = "LongRunningJobs";
}

/// <summary>Stands in for FFmpeg on an input that takes forever: writes some output, then runs until cancelled.</summary>
public sealed class NeverFinishingVideoProcessor : IVideoProcessor
{
    private readonly ConcurrentDictionary<Guid, TaskCompletionSource> _cancelled = new();

    public Task<Result<MediaMetadata>> ProbeAsync(string input, CancellationToken cancellationToken) =>
        throw new NotSupportedException("The Worker doesn't probe Videos.");

    public async Task<Result<MediaMetadata>> RunOperationAsync(
        OperationParameters parameters,
        string inputPath,
        string outputPath,
        CancellationToken cancellationToken)
    {
        // A partial output, like FFmpeg leaves behind when it is killed.
        await File.WriteAllTextAsync(outputPath, "partial output", cancellationToken);
        try
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }
        finally
        {
            CancelledFor(JobIdOf(outputPath)).TrySetResult();
        }

        throw new InvalidOperationException("Unreachable: the delay only ends by being cancelled.");
    }

    /// <summary>Completes once the run of the Job's Operation has been cancelled.</summary>
    public Task WhenCancelled(Guid jobId) => CancelledFor(jobId).Task;

    private TaskCompletionSource CancelledFor(Guid jobId) =>
        _cancelled.GetOrAdd(jobId, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));

    /// <summary>Each Job has its own working directory, named after its id.</summary>
    private static Guid JobIdOf(string outputPath) =>
        Guid.ParseExact(Path.GetFileName(Path.GetDirectoryName(outputPath))!, "N");
}
