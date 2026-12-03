namespace VideoProcessor.Core.Domain;

/// <summary>A User's request to run one Operation, with its parameters, on one Video.</summary>
/// <remarks>
/// A Job is claimed by a Worker in SQL (<c>FOR UPDATE SKIP LOCKED</c>), which sets Processing, the lease and the
/// claiming Worker, so there is no Claim method here.
/// </remarks>
public sealed class Job
{
    /// <summary>Error messages are for people and are cut to this length; FFmpeg's full output stays in the logs.</summary>
    public const int MaxErrorMessageLength = 500;

    public Guid Id { get; private set; }

    public Guid VideoId { get; private set; }

    public Operation Operation { get; private set; }

    public OperationParameters Parameters { get; private set; } = null!;

    public JobStatus Status { get; private set; }

    public string? ErrorMessage { get; private set; }

    public int AttemptCount { get; private set; }

    public DateTimeOffset? LeaseExpiresAt { get; private set; }

    /// <summary>The id of the Worker that last claimed the Job.</summary>
    public string? ClaimedBy { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? StartedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    /// <summary>The file the Job produced; set once it is Completed.</summary>
    public Output? Output { get; private set; }

    private Job()
    {
    }

    public static Job Submit(Guid videoId, OperationParameters parameters, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        VideoId = videoId,
        Operation = parameters.Operation,
        Parameters = parameters,
        Status = JobStatus.Pending,
        CreatedAt = now,
    };

    public void Complete(Output output, DateTimeOffset now)
    {
        EnsureProcessing();
        Status = JobStatus.Completed;
        Output = output;
        LeaseExpiresAt = null;
        CompletedAt = now;
    }

    public void Fail(string errorMessage, DateTimeOffset now)
    {
        EnsureProcessing();
        Status = JobStatus.Failed;
        ErrorMessage = Truncate(errorMessage.Trim());
        LeaseExpiresAt = null;
        CompletedAt = now;
    }

    private void EnsureProcessing()
    {
        // An invariant: only the Worker that claimed the Job finishes it.
        if (Status != JobStatus.Processing)
        {
            throw new InvalidOperationException($"Invariant violated: Job {Id} is {Status}, not Processing.");
        }
    }

    private static string Truncate(string text) =>
        text.Length <= MaxErrorMessageLength ? text : text[..(MaxErrorMessageLength - 1)] + "…";
}

public enum JobStatus
{
    Pending,
    Processing,
    Completed,
    Failed,
}
