using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VideoProcessor.Core.Data;
using VideoProcessor.Core.Infrastructure.Storage;

namespace VideoProcessor.Worker.Cleanup;

/// <summary>
/// Every <see cref="CleanupOptions.Interval"/>, deletes Videos that have been AwaitingUpload for longer than
/// <see cref="CleanupOptions.Cutoff"/>, with whatever was uploaded for them. A Confirm that failed partway can leave a
/// copy in the videos container as well as the upload, so both containers are cleared (ADR-0005).
/// </summary>
internal sealed class UnconfirmedVideoSweep(
    IServiceScopeFactory scopeFactory,
    IOptions<CleanupOptions> options,
    TimeProvider time,
    ILogger<UnconfirmedVideoSweep> logger) : BackgroundService
{
    /// <summary>How many Videos one statement deletes, so a large backlog doesn't hold row locks for long.</summary>
    private const int BatchSize = 100;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Leave the host's startup path before touching the database.
        await Task.Yield();

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await SweepAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                // The database or storage is unavailable. Videos still in the database are swept next time.
                logger.LogError(e, "Sweeping unconfirmed Videos failed.");
            }

            try
            {
                await Task.Delay(options.Value.Interval, time, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task SweepAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<VideoStorage>();
        var cutoff = time.GetUtcNow() - options.Value.Cutoff;

        var swept = 0;
        while (true)
        {
            var blobNames = await DeleteBatchAsync(db, cutoff, cancellationToken);
            foreach (var blobName in blobNames)
            {
                await DeleteBlobsAsync(storage, blobName, cancellationToken);
            }

            swept += blobNames.Count;
            if (blobNames.Count < BatchSize)
            {
                break;
            }
        }

        if (swept > 0)
        {
            logger.LogInformation("Deleted {Count} Videos that were never confirmed.", swept);
        }
    }

    /// <summary>
    /// Deletes up to <see cref="BatchSize"/> old AwaitingUpload Videos in one statement and returns their blob names.
    /// The rows go before the blobs, so a Confirm racing the sweep can never leave a Ready Video without its file:
    /// if Confirm saves first, the Video is no longer AwaitingUpload and the sweep skips it; if the sweep deletes
    /// first, Confirm's save fails. Rows another Worker's sweep has locked are skipped.
    /// </summary>
    private static async Task<List<string>> DeleteBatchAsync(
        AppDbContext db,
        DateTimeOffset cutoff,
        CancellationToken cancellationToken) =>
        await db.Database.SqlQuery<string>(
                $"""
                DELETE FROM "Videos"
                WHERE "Id" IN (
                    SELECT "Id" FROM "Videos"
                    WHERE "Status" = 'AwaitingUpload' AND "CreatedAt" < {cutoff}
                    ORDER BY "CreatedAt"
                    LIMIT {BatchSize}
                    FOR UPDATE SKIP LOCKED)
                RETURNING "BlobName" AS "Value"
                """)
            .ToListAsync(cancellationToken);

    /// <summary>Deletes the Video's upload and any copy in the videos container. Missing blobs are fine.</summary>
    private async Task DeleteBlobsAsync(VideoStorage storage, string blobName, CancellationToken cancellationToken)
    {
        await DeleteBlobAsync(storage.DeleteUploadAsync, "uploads", blobName, cancellationToken);
        await DeleteBlobAsync(storage.DeleteVideoAsync, "videos", blobName, cancellationToken);
    }

    private async Task DeleteBlobAsync(
        Func<string, CancellationToken, Task> delete,
        string container,
        string blobName,
        CancellationToken cancellationToken)
    {
        try
        {
            await delete(blobName, cancellationToken);
        }
        catch (Exception e)
        {
            // The row is gone, so no later sweep finds this blob again: name it for whoever cleans up by hand.
            logger.LogError(
                e, "Deleting blob {BlobName} from the {Container} container failed; it may be left behind.", blobName, container);
            if (e is OperationCanceledException)
            {
                throw;
            }
        }
    }
}
