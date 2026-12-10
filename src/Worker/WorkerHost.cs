using VideoProcessor.Core;
using VideoProcessor.Worker.JobProcessing;

namespace VideoProcessor.Worker;

/// <summary>Composes the Worker host. Integration tests use it to start the Worker in-process.</summary>
public static class WorkerHost
{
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
            .Validate(o => !string.IsNullOrWhiteSpace(o.WorkingDirectory), "Worker:WorkingDirectory is required.")
            .ValidateOnStart();
        builder.Services.AddScoped<JobRunner>();
        builder.Services.AddHostedService<JobClaimLoop>();

        return builder;
    }
}
