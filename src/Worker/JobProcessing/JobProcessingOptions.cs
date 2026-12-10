namespace VideoProcessor.Worker.JobProcessing;

/// <summary>How the Worker claims and runs Jobs, bound from the "Worker" configuration section.</summary>
public sealed class JobProcessingOptions
{
    public const string SectionName = "Worker";

    /// <summary>How many Jobs this Worker runs at the same time.</summary>
    public int Concurrency { get; set; } = 2;

    /// <summary>How long an idle Worker waits before looking for Pending Jobs again.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How long a claim lasts before another Worker may take the Job over. The Worker running the Job renews it
    /// every third of this, so only a Worker that has stopped lets it run out.
    /// </summary>
    public TimeSpan LeaseDuration { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>How many times a Job may be claimed. A Job whose lease runs out on its last attempt is Failed.</summary>
    public int MaxAttempts { get; set; } = 3;

    /// <summary>How long one attempt at a Job may run before it is stopped and the Job Failed.</summary>
    public TimeSpan MaxRunTime { get; set; } = TimeSpan.FromHours(2);

    /// <summary>Where each Job gets its own temporary working directory, deleted when the Job ends.</summary>
    public string WorkingDirectory { get; set; } = Path.Combine(Path.GetTempPath(), "videoprocessor-worker");
}
