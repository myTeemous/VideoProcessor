using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VideoProcessor.Api.Common;
using VideoProcessor.Core.Data;
using VideoProcessor.Core.Domain;
using VideoProcessor.Core.Infrastructure;
using VideoProcessor.Core.Infrastructure.Storage;

namespace VideoProcessor.Api.Features.Videos.ConfirmUpload;

public sealed record ConfirmUploadResponse(
    Guid Id,
    string FileName,
    VideoStatus Status,
    VideoRejectionReason? RejectionReason,
    long DeclaredSize,
    long? Size,
    MediaMetadataDto? Metadata,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ConfirmedAt);

/// <summary>
/// The Videos this Api instance is confirming. Each Confirm makes a full-size copy, so running one at a time per Video
/// stops repeated requests from multiplying storage. Only a limit: Confirms on other instances can still overlap, which
/// separate copy names and the row version keep safe (ADR-0005).
/// </summary>
public sealed class ConfirmsInProgress
{
    private readonly ConcurrentDictionary<Guid, byte> _videoIds = new();

    public bool TryStart(Guid videoId) => _videoIds.TryAdd(videoId, 0);

    public void End(Guid videoId) => _videoIds.TryRemove(videoId, out _);
}

/// <summary>Validates an uploaded blob (ADR-0004) and makes its Video Ready or Rejected.</summary>
public sealed class ConfirmUploadHandler(
    AppDbContext db,
    VideoStorage storage,
    IVideoProcessor videoProcessor,
    IOptions<UploadOptions> options,
    TimeProvider time,
    ConfirmsInProgress inProgress,
    ILogger<ConfirmUploadHandler> logger)
{
    /// <summary>
    /// How long deleting an unwanted copy may take. It goes on even if the request is aborted, up to this limit.
    /// </summary>
    private static readonly TimeSpan CopyDeletionGracePeriod = TimeSpan.FromSeconds(30);

    public async Task<Result<ConfirmUploadResponse>> HandleAsync(
        string userId,
        Guid videoId,
        CancellationToken cancellationToken)
    {
        var video = await db.Videos.SingleOrDefaultAsync(v => v.Id == videoId && v.UserId == userId, cancellationToken);
        if (video is null)
        {
            return Error.NotFound("video.not_found", $"Video {videoId} was not found.");
        }

        if (video.Status != VideoStatus.AwaitingUpload)
        {
            return Error.Conflict("video.not_awaiting_upload", $"Video {videoId} is {video.Status}, not AwaitingUpload.");
        }

        if (!inProgress.TryStart(videoId))
        {
            return Error.Conflict("video.confirm_in_progress", $"Video {videoId} is already being confirmed.");
        }

        try
        {
            return await ConfirmAsync(video, cancellationToken);
        }
        finally
        {
            inProgress.End(videoId);
        }
    }

    private async Task<Result<ConfirmUploadResponse>> ConfirmAsync(Video video, CancellationToken cancellationToken)
    {
        if (await storage.GetUploadSizeAsync(video.BlobName, cancellationToken) is not { } uploadSize)
        {
            return Error.Validation("video.blob_missing", "No file has been uploaded for this Video.");
        }

        var uploadName = video.BlobName;
        var copyName = VideoStorage.NewCopyName(uploadName);
        try
        {
            await Validate(video, copyName, uploadSize, cancellationToken);
        }
        catch
        {
            await DeleteCopyAsync(copyName);

            // A Confirm on another instance that won meanwhile deleted the upload and this copy: that is a lost race,
            // not a failure.
            if (!await db.Videos.AnyAsync(
                v => v.Id == video.Id && v.Status == VideoStatus.AwaitingUpload, cancellationToken))
            {
                return ConfirmedElsewhere(video);
            }

            throw;
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // The request that won owns the upload and its own copy; leave them alone.
            await DeleteCopyAsync(copyName);
            return ConfirmedElsewhere(video);
        }

        // Any other failure to save leaves the copy: the save may have gone through, making it a Ready Video's file.
        // A later Confirm or the sweep deletes it if not.

        // Drop copies left by earlier Confirms that were interrupted: the sweep only looks at Videos AwaitingUpload.
        // A Rejected Video keeps no file at all.
        await DeleteOtherCopiesAsync(uploadName, keep: video.Status == VideoStatus.Ready ? copyName : null);

        // The Upload slot is spent.
        await storage.DeleteUploadAsync(uploadName, cancellationToken);

        return ToResponse(video);
    }

    private async Task Validate(Video video, string copyName, long uploadSize, CancellationToken cancellationToken)
    {
        // The declared size was only a hint; the blob itself must be within the limit.
        // Checked before copying so an oversized upload is never copied.
        if (uploadSize > options.Value.MaxSizeBytes)
        {
            video.Reject(uploadSize, VideoRejectionReason.TooLarge, time.GetUtcNow());
            return;
        }

        // From here on only the copy counts: the upload can still change through its Upload slot URL.
        var size = await storage.CopyUploadToVideosAsync(video.BlobName, copyName, cancellationToken);
        if (size > options.Value.MaxSizeBytes)
        {
            video.Reject(size, VideoRejectionReason.TooLarge, time.GetUtcNow());
            return;
        }

        if (size == 0)
        {
            video.Reject(size, VideoRejectionReason.NotAVideo, time.GetUtcNow());
            return;
        }

        var readUrl = storage.GetVideoReadUrl(copyName, options.Value.ProbeUrlLifetime);
        var probe = await videoProcessor.ProbeAsync(readUrl.AbsoluteUri, cancellationToken);
        var now = time.GetUtcNow();

        if (!probe.IsSuccess || !probe.Value.HasVideo)
        {
            video.Reject(size, VideoRejectionReason.NotAVideo, now);
        }
        else if (!options.Value.AllowedContainers.Contains(probe.Value.Container, StringComparer.OrdinalIgnoreCase))
        {
            video.Reject(size, VideoRejectionReason.ContainerNotAllowed, now);
        }
        else
        {
            video.MarkReady(copyName, size, probe.Value, now);
        }
    }

    private static Error ConfirmedElsewhere(Video video) =>
        Error.Conflict("video.not_awaiting_upload", $"Video {video.Id} was confirmed by another request.");

    private Task DeleteCopyAsync(string copyName) =>
        TryDeleteAsync(copyName, ct => storage.DeleteCopyAsync(copyName, ct));

    private Task DeleteOtherCopiesAsync(string uploadName, string? keep) =>
        TryDeleteAsync(uploadName, ct => storage.DeleteCopiesAsync(uploadName, keep, ct));

    /// <summary>
    /// Deletes unwanted copies. A failure is only logged, so it can't hide how the Confirm ended; the copies then go with
    /// a later Confirm, or when the Video is deleted or swept.
    /// </summary>
    private async Task TryDeleteAsync(string blobName, Func<CancellationToken, Task> delete)
    {
        using var grace = new CancellationTokenSource(CopyDeletionGracePeriod);
        try
        {
            await delete(grace.Token);
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Could not delete unwanted copies of {BlobName}.", blobName);
        }
    }

    private static ConfirmUploadResponse ToResponse(Video video) => new(
        video.Id,
        video.FileName,
        video.Status,
        video.RejectionReason,
        video.DeclaredSize,
        video.Size,
        MediaMetadataDto.From(video.Metadata),
        video.CreatedAt,
        video.ConfirmedAt);
}

public static class ConfirmUploadEndpoint
{
    public static void Map(IEndpointRouteBuilder videos) =>
        videos.MapPost("/{id:guid}/confirm", async (
                Guid id,
                ClaimsPrincipal user,
                ConfirmUploadHandler handler,
                CancellationToken cancellationToken) =>
            {
                var result = await handler.HandleAsync(user.GetUserId(), id, cancellationToken);
                return result.ToHttpResult(TypedResults.Ok);
            })
            .WithName("ConfirmUpload")
            .WithSummary("Confirm an upload")
            .WithDescription(
                "Validates the uploaded file with FFprobe and makes the Video Ready with its metadata, "
                + "or Rejected with a reason.")
            .Produces<ConfirmUploadResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
}
