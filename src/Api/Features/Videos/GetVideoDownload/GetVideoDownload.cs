using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VideoProcessor.Api.Common;
using VideoProcessor.Core.Data;
using VideoProcessor.Core.Domain;
using VideoProcessor.Core.Infrastructure.Storage;

namespace VideoProcessor.Api.Features.Videos.GetVideoDownload;

/// <summary>Download link settings, bound from the "Downloads" configuration section.</summary>
public sealed class DownloadOptions
{
    public const string SectionName = "Downloads";

    /// <summary>How long a download link's read-only URL stays valid.</summary>
    public TimeSpan UrlLifetime { get; set; } = TimeSpan.FromMinutes(15);
}

public sealed record GetVideoDownloadResponse(Uri Url, DateTimeOffset ExpiresAt);

public sealed class GetVideoDownloadHandler(
    AppDbContext db,
    VideoStorage storage,
    IOptions<DownloadOptions> options,
    TimeProvider time)
{
    public async Task<Result<GetVideoDownloadResponse>> HandleAsync(
        string userId,
        Guid videoId,
        CancellationToken cancellationToken)
    {
        var video = await db.Videos
            .AsNoTracking()
            .SingleOrDefaultAsync(v => v.Id == videoId && v.UserId == userId, cancellationToken);

        if (video is null)
        {
            return Error.NotFound("video.not_found", $"Video {videoId} was not found.");
        }

        // Only a Ready Video has a validated file in the videos container.
        if (video.Status != VideoStatus.Ready)
        {
            return Error.Conflict("video.not_ready", $"Video {videoId} is {video.Status}, not Ready.");
        }

        var expiresAt = time.GetUtcNow().Add(options.Value.UrlLifetime);
        return new GetVideoDownloadResponse(storage.GetVideoReadUrl(video.BlobName, expiresAt), expiresAt);
    }
}

public static class GetVideoDownloadEndpoint
{
    public static void Map(IEndpointRouteBuilder videos) =>
        videos.MapGet("/{id:guid}/download", async (
                Guid id,
                ClaimsPrincipal user,
                GetVideoDownloadHandler handler,
                CancellationToken cancellationToken) =>
            {
                var result = await handler.HandleAsync(user.GetUserId(), id, cancellationToken);
                return result.ToHttpResult(TypedResults.Ok);
            })
            .WithName("GetVideoDownload")
            .WithSummary("Get a Video's download link")
            .WithDescription("Returns a short-lived, read-only URL for the original file of a Ready Video.")
            .Produces<GetVideoDownloadResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
}
