using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VideoProcessor.Core.Data;

namespace VideoProcessor.Worker.JobProcessing;

/// <summary>
/// Polls PostgreSQL for Pending Jobs and runs them, up to <see cref="JobProcessingOptions.Concurrency"/> at a time
/// (ADR-0002). Claims use <c>FOR UPDATE SKIP LOCKED</c>, so any number of Workers can share the queue without two of
/// them ever claiming the same Job.
/// </summary>
internal sealed class JobClaimLoop(
    IServiceScopeFactory scopeFactory,
    IOptions<JobProcessingOptions> options,
    TimeProvider time,
    ILogger<JobClaimLoop> logger) : BackgroundService
{
    /// <summary>Identifies this Worker instance on the Jobs it claims.</summary>
    private readonly string _workerId = $"{Environment.MachineName}-{Guid.NewGuid():N}";

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation(
            "Worker {WorkerId} processing up to {Concurrency} Jobs at a time.", _workerId, options.Value.Concurrency);

        return Task.WhenAll(Enumerable.Range(0, options.Value.Concurrency).Select(_ => RunSlotAsync(stoppingToken)));
    }

    /// <summary>One unit of concurrency: runs Jobs one after another, and waits a poll interval when none is Pending.</summary>
    private async Task RunSlotAsync(CancellationToken stoppingToken)
    {
        // Leave the host's startup path before touching the database.
        await Task.Yield();

        while (!stoppingToken.IsCancellationRequested)
        {
            bool ranJob;
            try
            {
                ranJob = await TryRunNextJobAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                // An infrastructure failure (storage, database, FFmpeg missing). The Job stays Processing until its
                // lease expires; wait before polling again so a persistent outage doesn't spin.
                logger.LogError(e, "Running a Job failed.");
                ranJob = false;
            }

            if (!ranJob)
            {
                try
                {
                    await Task.Delay(options.Value.PollInterval, time, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }

    private async Task<bool> TryRunNextJobAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        await RecoverExpiredJobsAsync(db, cancellationToken);
        if (await ClaimNextJobAsync(db, cancellationToken) is not { } claim)
        {
            return false;
        }

        await scope.ServiceProvider.GetRequiredService<JobRunner>().RunAsync(claim, cancellationToken);
        return true;
    }

    /// <summary>
    /// Takes back Processing Jobs whose lease has run out, which means their run stopped without recording an end
    /// (the Worker died or shut down, or an infrastructure failure was thrown):
    /// back to Pending while attempts remain, otherwise Failed. Any Worker may do this. A Worker whose Job is taken
    /// back finds out when it next renews the lease, and stops.
    /// </summary>
    private async Task RecoverExpiredJobsAsync(AppDbContext db, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var maxAttempts = options.Value.MaxAttempts;

        var recovered = await db.Database.ExecuteSqlAsync(
            $"""
            UPDATE "Jobs"
            SET "Status" = CASE WHEN "AttemptCount" < {maxAttempts} THEN 'Pending' ELSE 'Failed' END,
                "ErrorMessage" = CASE WHEN "AttemptCount" < {maxAttempts} THEN NULL ELSE {OutOfAttemptsMessage} END,
                "CompletedAt" = CASE WHEN "AttemptCount" < {maxAttempts} THEN NULL ELSE {now} END,
                "LeaseExpiresAt" = NULL
            WHERE "Status" = 'Processing' AND "LeaseExpiresAt" < {now}
            """,
            cancellationToken);

        if (recovered > 0)
        {
            logger.LogWarning("Took back {Count} Jobs whose run stopped without finishing.", recovered);
        }
    }

    private const string OutOfAttemptsMessage =
        "The Job ran out of attempts: every time it was tried, its run stopped before finishing.";

    /// <summary>Claims the oldest Pending Job in one statement, or returns null when there is none.</summary>
    private async Task<JobClaim?> ClaimNextJobAsync(AppDbContext db, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var leaseExpiresAt = now.Add(options.Value.LeaseDuration);

        var claimed = await db.Database.SqlQuery<JobClaim>(
                $"""
                UPDATE "Jobs"
                SET "Status" = 'Processing',
                    "ClaimedBy" = {_workerId},
                    "AttemptCount" = "AttemptCount" + 1,
                    "LeaseExpiresAt" = {leaseExpiresAt},
                    "StartedAt" = {now}
                WHERE "Id" = (
                    SELECT "Id" FROM "Jobs"
                    WHERE "Status" = 'Pending'
                    ORDER BY "CreatedAt"
                    LIMIT 1
                    FOR UPDATE SKIP LOCKED)
                RETURNING "Id" AS "JobId", "AttemptCount" AS "Attempt"
                """)
            .ToListAsync(cancellationToken);

        return claimed is [var claim] ? claim : null;
    }
}

/// <summary>One claim on a Job: its <paramref name="Attempt"/> number tells this claim apart from earlier and later ones.</summary>
internal sealed record JobClaim(Guid JobId, int Attempt);
