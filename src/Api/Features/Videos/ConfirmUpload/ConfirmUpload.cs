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

/// <summary>Validates an uploaded blob (ADR-0004) and makes its Video Ready or Rejected.</summary>
public sealed class ConfirmUploadHandler(
    AppDbContext db,
    VideoStorage storage,
    IVideoProcessor videoProcessor,
    IOptions<UploadOptions> options,
    TimeProvider time,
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
            return Error.Conflict("video.not_awaiting_upload", $"Video {videoId} was confirmed by another request.");
        }

        // Any other failure to save leaves the copy: the save may have gone through, making it a Ready Video's file.

        // The Upload slot is spent. A Rejected Video keeps no file.
        if (video.Status == VideoStatus.Rejected)
        {
            await DeleteCopyAsync(copyName);
        }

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

    /// <summary>
    /// Deletes this Confirm's copy. A failure is only logged, so it can't hide how the Confirm ended; the copy then goes
    /// when the Video is deleted or swept.
    /// </summary>
    private async Task DeleteCopyAsync(string copyName)
    {
        using var grace = new CancellationTokenSource(CopyDeletionGracePeriod);
        try
        {
            await storage.DeleteCopyAsync(copyName, grace.Token);
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Could not delete the unwanted copy {BlobName}.", copyName);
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
