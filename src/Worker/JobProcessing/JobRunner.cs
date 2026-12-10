using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VideoProcessor.Core.Data;
using VideoProcessor.Core.Domain;
using VideoProcessor.Core.Infrastructure;
using VideoProcessor.Core.Infrastructure.Storage;
using VideoProcessor.Core.Operations;

namespace VideoProcessor.Worker.JobProcessing;

/// <summary>
/// Runs one claimed Job: downloads its Video to a working directory, runs the Operation, uploads the Output and
/// records how the Job ended. Knows nothing about individual Operations; <see cref="OutputFormat"/> and the
/// <see cref="IVideoProcessor"/> do.
/// </summary>
/// <remarks>
/// While the Job runs, the claim's lease is renewed every third of <see cref="JobProcessingOptions.LeaseDuration"/>.
/// The run stops, and the Job is left alone, when a renewal finds the claim gone: the Job was taken back after a
/// lease ran out, or deleted with its Video. It also stops, and the Job is Failed, after
/// <see cref="JobProcessingOptions.MaxRunTime"/>.
/// </remarks>
internal sealed class JobRunner(
    AppDbContext db,
    VideoStorage videoStorage,
    OutputStorage outputStorage,
    IVideoProcessor videoProcessor,
    IOptions<JobProcessingOptions> options,
    TimeProvider time,
    ILogger<JobRunner> logger)
{
    public async Task RunAsync(JobClaim claim, CancellationToken stoppingToken)
    {
        // Deleting a Video deletes its Jobs, so a Job whose Video is gone is gone too: drop it.
        var job = await db.Jobs.SingleOrDefaultAsync(j => j.Id == claim.JobId, stoppingToken);
        var video = job is null
            ? null
            : await db.Videos.AsNoTracking().SingleOrDefaultAsync(v => v.Id == job.VideoId, stoppingToken);
        if (job is null || video is null)
        {
            logger.LogInformation("Job {JobId} or its Video no longer exists; dropping it.", claim.JobId);
            return;
        }

        // The loaded Job's Status and AttemptCount are the concurrency tokens the final save checks, so they must be
        // this claim's. They can only differ if the Job was taken back between the claim and this load.
        if (job.Status != JobStatus.Processing || job.AttemptCount != claim.Attempt)
        {
            logger.LogInformation("Job {JobId} was taken back before it started; dropping it.", job.Id);
            return;
        }

        using var timeLimit = new CancellationTokenSource(options.Value.MaxRunTime, time);
        using var claimLost = new CancellationTokenSource();
        using var run = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, timeLimit.Token, claimLost.Token);
        using var stopRenewing = new CancellationTokenSource();
        var renewal = RenewLeaseAsync(claim, claimLost, stopRenewing.Token);

        var workingDirectory = Path.Combine(options.Value.WorkingDirectory, job.Id.ToString("N"));
        Directory.CreateDirectory(workingDirectory);
        Result<Output>? outcome = null;
        try
        {
            outcome = await ProduceOutputAsync(job, video, workingDirectory, run.Token);
        }
        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested
                                                 && (timeLimit.IsCancellationRequested || claimLost.IsCancellationRequested))
        {
            // Cancelling killed FFmpeg; what to record is decided below.
        }
        finally
        {
            await stopRenewing.CancelAsync();
            await renewal;

            // Before the Job is marked finished, so nothing of a finished Job is left on disk.
            DeleteWorkingDirectory(workingDirectory);
        }

        if (claimLost.IsCancellationRequested)
        {
            logger.LogInformation("Job {JobId} is no longer this Worker's to finish; dropping it.", job.Id);
            await DeleteOutputAsync(outcome);
            return;
        }

        var now = time.GetUtcNow();
        if (outcome is null)
        {
            job.Fail($"The Job ran longer than the time limit of {Describe(options.Value.MaxRunTime)} and was stopped.", now);
            logger.LogWarning("Job {JobId} exceeded the time limit of {MaxRunTime}.", job.Id, options.Value.MaxRunTime);
        }
        else if (outcome.IsSuccess)
        {
            job.Complete(outcome.Value, now);
            logger.LogInformation("Job {JobId} completed.", job.Id);
        }
        else
        {
            job.Fail(outcome.Error.Message, now);
            logger.LogInformation("Job {JobId} failed: {Error}", job.Id, outcome.Error.Message);
        }

        try
        {
            // Status and AttemptCount are concurrency tokens: this saves only if the claim still holds. Not cancelled
            // by shutdown: the work is done, and recording it is one short statement.
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Taken back or deleted after the last renewal.
            logger.LogInformation("Job {JobId} changed while it ran; dropping its result.", job.Id);
            await DeleteOutputAsync(outcome);
        }
    }

    private async Task<Result<Output>> ProduceOutputAsync(
        Job job,
        Video video,
        string workingDirectory,
        CancellationToken cancellationToken)
    {
        var format = OutputFormat.For(job.Parameters);
        var inputPath = Path.Combine(workingDirectory, "input");
        var outputPath = Path.Combine(workingDirectory, $"output.{format.Extension}");

        await videoStorage.DownloadVideoAsync(video.BlobName, inputPath, cancellationToken);

        var run = await videoProcessor.RunOperationAsync(job.Parameters, inputPath, outputPath, cancellationToken);
        if (!run.IsSuccess)
        {
            return run.Error;
        }

        var blobName = $"{Guid.NewGuid():N}.{format.Extension}";
        await outputStorage.UploadAsync(blobName, outputPath, format.ContentType, cancellationToken);

        return Output.Create(format.MediaType, blobName, new FileInfo(outputPath).Length, format.ContentType, run.Value);
    }

    /// <summary>
    /// Extends the claim's lease until <paramref name="stop"/> is cancelled. Cancels <paramref name="claimLost"/> when
    /// the claim no longer holds. A renewal that fails (the database unreachable) is retried at the next interval; if
    /// the lease runs out meanwhile, the Job is taken back and the next renewal finds out.
    /// </summary>
    private async Task RenewLeaseAsync(JobClaim claim, CancellationTokenSource claimLost, CancellationToken stop)
    {
        using var timer = new PeriodicTimer(options.Value.LeaseDuration / 3, time);
        try
        {
            while (await timer.WaitForNextTickAsync(stop))
            {
                try
                {
                    var leaseExpiresAt = time.GetUtcNow().Add(options.Value.LeaseDuration);
                    var renewed = await db.Database.ExecuteSqlAsync(
                        $"""
                        UPDATE "Jobs" SET "LeaseExpiresAt" = {leaseExpiresAt}
                        WHERE "Id" = {claim.JobId} AND "Status" = 'Processing' AND "AttemptCount" = {claim.Attempt}
                        """,
                        stop);
                    if (renewed == 0)
                    {
                        await claimLost.CancelAsync();
                        return;
                    }
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    logger.LogWarning(e, "Renewing the lease of Job {JobId} failed.", claim.JobId);
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The run ended.
        }
    }

    /// <summary>
    /// Deletes an Output that was uploaded but will never be recorded. Not cancellable: it is cleanup, and runs
    /// after the run's tokens may already be cancelled.
    /// </summary>
    private async Task DeleteOutputAsync(Result<Output>? outcome)
    {
        if (outcome is not { IsSuccess: true })
        {
            return;
        }

        try
        {
            await outputStorage.DeleteIfExistsAsync(outcome.Value.BlobName, CancellationToken.None);
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Could not delete the unrecorded Output {BlobName}.", outcome.Value.BlobName);
        }
    }

    private void DeleteWorkingDirectory(string path)
    {
        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(e, "Could not delete the working directory {Path}.", path);
        }
    }

    /// <summary>"2 hours", "30 minutes", or the TimeSpan itself when it isn't a whole number of either.</summary>
    private static string Describe(TimeSpan duration) => duration switch
    {
        { TotalHours: 1 } => "1 hour",
        { Ticks: var t } when t % TimeSpan.TicksPerHour == 0 => $"{duration.TotalHours:0} hours",
        { TotalMinutes: 1 } => "1 minute",
        { Ticks: var t } when t % TimeSpan.TicksPerMinute == 0 => $"{duration.TotalMinutes:0} minutes",
        _ => duration.ToString(),
    };
}
