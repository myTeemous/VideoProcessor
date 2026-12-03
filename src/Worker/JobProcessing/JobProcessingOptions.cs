namespace VideoProcessor.Worker.JobProcessing;

/// <summary>How the Worker claims and runs Jobs, bound from the "Worker" configuration section.</summary>
public sealed class JobProcessingOptions
{
    public const string SectionName = "Worker";

    /// <summary>How many Jobs this Worker runs at the same time.</summary>
    public int Concurrency { get; set; } = 2;

    /// <summary>How long an idle Worker waits before looking for Pending Jobs again.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>How long a claim lasts before another Worker may take the Job over.</summary>
    public TimeSpan LeaseDuration { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Where each Job gets its own temporary working directory, deleted when the Job ends.</summary>
    public string WorkingDirectory { get; set; } = Path.Combine(Path.GetTempPath(), "videoprocessor-worker");
}
