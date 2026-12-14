using VideoProcessor.Core;
using VideoProcessor.Worker.Cleanup;
using VideoProcessor.Worker.JobProcessing;

namespace VideoProcessor.Worker;

/// <summary>Composes the Worker host. Integration tests use it to start the Worker in-process.</summary>
public static class WorkerHost
{
    private static readonly TimeSpan MaxTimerPeriod = TimeSpan.FromDays(49);

    public static HostApplicationBuilder CreateBuilder(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);
        builder.Services.AddCore();

        builder.Services.AddOptions<JobProcessingOptions>()
            .BindConfiguration(JobProcessingOptions.SectionName)
            .Validate(o => o.Concurrency > 0, "Worker:Concurrency must be positive.")
            .Validate(o => o.PollInterval > TimeSpan.Zero, "Worker:PollInterval must be positive.")
            .Validate(o => o.LeaseDuration > TimeSpan.Zero, "Worker:LeaseDuration must be positive.")
            .Validate(o => o.MaxAttempts > 0, "Worker:MaxAttempts must be positive.")
            .Validate(o => o.MaxRunTime > TimeSpan.Zero, "Worker:MaxRunTime must be positive.")
            // Timers built on these (renewal every third of the lease, the run's time limit) take whole
            // milliseconds up to uint.MaxValue - 1, about 49 days.
            .Validate(o => o.LeaseDuration / 3 >= TimeSpan.FromMilliseconds(1), "Worker:LeaseDuration must be at least 3 ms.")
            .Validate(o => o.LeaseDuration <= MaxTimerPeriod, "Worker:LeaseDuration must be at most 49 days.")
            .Validate(o => o.MaxRunTime <= MaxTimerPeriod, "Worker:MaxRunTime must be at most 49 days.")
            .Validate(o => !string.IsNullOrWhiteSpace(o.WorkingDirectory), "Worker:WorkingDirectory is required.")
            .ValidateOnStart();
        builder.Services.AddScoped<JobRunner>();
        builder.Services.AddHostedService<JobClaimLoop>();

        builder.Services.AddOptions<CleanupOptions>()
            .BindConfiguration(CleanupOptions.SectionName)
            .Validate(o => o.Interval > TimeSpan.Zero, "Cleanup:Interval must be positive.")
            .Validate(o => o.Interval <= MaxTimerPeriod, "Cleanup:Interval must be at most 49 days.")
            .Validate(o => o.Cutoff > TimeSpan.Zero, "Cleanup:Cutoff must be positive.")
            .ValidateOnStart();
        builder.Services.AddHostedService<UnconfirmedVideoSweep>();

        return builder;
    }
}
