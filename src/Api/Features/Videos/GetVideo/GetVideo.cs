using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using VideoProcessor.Api.Common;
using VideoProcessor.Core.Data;
using VideoProcessor.Core.Domain;

namespace VideoProcessor.Api.Features.Videos.GetVideo;

public sealed record GetVideoResponse(
    Guid Id,
    string FileName,
    VideoStatus Status,
    VideoRejectionReason? RejectionReason,
    long DeclaredSize,
    long? Size,
    MediaMetadataDto? Metadata,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ConfirmedAt);

public sealed class GetVideoHandler(AppDbContext db)
{
    public async Task<Result<GetVideoResponse>> HandleAsync(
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

        return new GetVideoResponse(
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
}

public static class GetVideoEndpoint
{
    public static void Map(IEndpointRouteBuilder videos) =>
        videos.MapGet("/{id:guid}", async (
                Guid id,
                ClaimsPrincipal user,
                GetVideoHandler handler,
                CancellationToken cancellationToken) =>
            {
                var result = await handler.HandleAsync(user.GetUserId(), id, cancellationToken);
                return result.ToHttpResult(TypedResults.Ok);
            })
            .WithName("GetVideo")
            .WithSummary("Get a Video")
            .WithDescription(
                "Returns one of the User's Videos: its status, sizes, metadata when Ready "
                + "and rejection reason when Rejected.")
            .Produces<GetVideoResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);
}
