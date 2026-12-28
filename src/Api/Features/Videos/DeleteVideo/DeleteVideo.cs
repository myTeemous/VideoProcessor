using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using VideoProcessor.Api.Common;
using VideoProcessor.Core.Data;
using VideoProcessor.Core.Domain;
using VideoProcessor.Core.Infrastructure.Storage;

namespace VideoProcessor.Api.Features.Videos.DeleteVideo;

/// <summary>The Video is gone, with its Jobs and Outputs.</summary>
public sealed record VideoDeleted;

/// <summary>
/// Deletes a Video with its Jobs and Outputs, then their files. Refused while one of its Jobs is Processing, since a
/// Worker is using its file; Pending Jobs simply go with it.
/// </summary>
public sealed class DeleteVideoHandler(
    AppDbContext db,
    VideoStorage videoStorage,
    OutputStorage outputStorage,
    ILogger<DeleteVideoHandler> logger)
{
    /// <summary>
    /// How long deleting the files may take once the rows are gone. Nothing can find these files afterwards, so their
    /// deletion goes on even if the request is aborted, up to this limit.
    /// </summary>
    private static readonly TimeSpan FileDeletionGracePeriod = TimeSpan.FromMinutes(1);

    public async Task<Result<VideoDeleted>> HandleAsync(
        string userId,
        Guid videoId,
        CancellationToken cancellationToken)
    {
        string videoBlobName;
        List<string> outputBlobNames;

        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            // Locking the Video row makes a concurrent Job submission for it wait until this transaction ends, so no
            // Job can be added behind the check below. That submission then fails its foreign key, which the
            // Processing handlers don't map yet, so its client sees a 500.
            var blobName = await db.Database.SqlQuery<string>(
                    $"""
                    SELECT "BlobName" AS "Value" FROM "Videos"
                    WHERE "Id" = {videoId} AND "UserId" = {userId}
                    FOR UPDATE
                    """)
                .SingleOrDefaultAsync(cancellationToken);
            if (blobName is null)
            {
                return Error.NotFound("video.not_found", $"Video {videoId} was not found.");
            }

            // Locking the Jobs makes a Worker's claim (FOR UPDATE SKIP LOCKED) skip them, so a Pending Job seen here
            // can't start before it is deleted; one a Worker claimed before the lock is seen as Processing.
            var jobs = await db.Database.SqlQuery<JobRow>(
                    $"""
                    SELECT j."Status", o."BlobName" AS "OutputBlobName"
                    FROM "Jobs" j LEFT JOIN "Outputs" o ON o."JobId" = j."Id"
                    WHERE j."VideoId" = {videoId}
                    FOR UPDATE OF j
                    """)
                .ToListAsync(cancellationToken);
            if (jobs.Any(j => j.Status == nameof(JobStatus.Processing)))
            {
                return Error.Conflict(
                    "video.job_processing", $"Video {videoId} has a Job that is Processing; try again once it ends.");
            }

            // Its Jobs and their Outputs go with it (cascade).
            await db.Videos.Where(v => v.Id == videoId).ExecuteDeleteAsync(cancellationToken);

            // Not cancelled by the request: if the client aborted mid-commit, the rows could be gone with the
            // cancellation still thrown here, and then no one would delete the files.
            await transaction.CommitAsync(CancellationToken.None);

            videoBlobName = blobName;
            outputBlobNames = [.. jobs.Select(j => j.OutputBlobName).OfType<string>()];
        }

        await DeleteFilesAsync(videoBlobName, outputBlobNames);
        return new VideoDeleted();
    }

    /// <summary>
    /// Deletes the Video's file, from both containers since a Confirm that failed may have left an upload or a copy
    /// (ADR-0005), and its Outputs' files. Every file is tried; a failure is logged, not returned: the Video is
    /// already deleted.
    /// </summary>
    private async Task DeleteFilesAsync(string videoBlobName, List<string> outputBlobNames)
    {
        using var grace = new CancellationTokenSource(FileDeletionGracePeriod);

        await DeleteFileAsync(videoStorage.DeleteUploadAsync, "uploads", videoBlobName, grace.Token);
        await DeleteFileAsync(videoStorage.DeleteAllCopiesAsync, "videos", videoBlobName, grace.Token);
        foreach (var outputBlobName in outputBlobNames)
        {
            await DeleteFileAsync(outputStorage.DeleteIfExistsAsync, "outputs", outputBlobName, grace.Token);
        }
    }

    private async Task DeleteFileAsync(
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
            logger.LogError(
                e, "Deleting blob {BlobName} from the {Container} container failed; it may be left behind.", blobName, container);
        }
    }

    private sealed record JobRow(string Status, string? OutputBlobName);
}

public static class DeleteVideoEndpoint
{
    public static void Map(IEndpointRouteBuilder videos) =>
        videos.MapDelete("/{id:guid}", async (
                Guid id,
                ClaimsPrincipal user,
                DeleteVideoHandler handler,
                CancellationToken cancellationToken) =>
            {
                var result = await handler.HandleAsync(user.GetUserId(), id, cancellationToken);
                return result.ToHttpResult(_ => TypedResults.NoContent());
            })
            .WithName("DeleteVideo")
            .WithSummary("Delete a Video")
            .WithDescription(
                "Deletes one of the User's Videos with all its Jobs and Outputs, and their files. Pending Jobs are "
                + "deleted and never run. Refused with 409 while one of the Video's Jobs is Processing.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
}
