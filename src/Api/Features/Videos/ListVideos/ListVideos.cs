using System.Security.Claims;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using VideoProcessor.Api.Common;
using VideoProcessor.Core.Data;
using VideoProcessor.Core.Domain;

namespace VideoProcessor.Api.Features.Videos.ListVideos;

/// <summary>Which page of the User's Videos to return; pages start at 1.</summary>
public sealed record ListVideosRequest(int Page = 1, int PageSize = ListVideosRequest.DefaultPageSize)
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;
    public const int MaxPage = int.MaxValue / MaxPageSize;
}

internal sealed class ListVideosRequestValidator : AbstractValidator<ListVideosRequest>
{
    public ListVideosRequestValidator()
    {
        // The upper bound keeps the number of Videos skipped within an int.
        RuleFor(r => r.Page).InclusiveBetween(1, ListVideosRequest.MaxPage);
        RuleFor(r => r.PageSize).InclusiveBetween(1, ListVideosRequest.MaxPageSize);
    }
}

public sealed record ListVideosResponse(IReadOnlyList<VideoDto> Items, int Page, int PageSize, int TotalCount);

public sealed record VideoDto(
    Guid Id,
    string FileName,
    VideoStatus Status,
    VideoRejectionReason? RejectionReason,
    long DeclaredSize,
    long? Size,
    MediaMetadataDto? Metadata,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ConfirmedAt);

public sealed class ListVideosHandler(AppDbContext db)
{
    public async Task<Result<ListVideosResponse>> HandleAsync(
        string userId,
        ListVideosRequest request,
        CancellationToken cancellationToken)
    {
        var videos = db.Videos.AsNoTracking().Where(v => v.UserId == userId);

        var totalCount = await videos.CountAsync(cancellationToken);
        var page = await videos
            .OrderByDescending(v => v.CreatedAt)
            .ThenByDescending(v => v.Id)
            .Skip((request.Page - 1) * request.PageSize)
            .Take(request.PageSize)
            .ToListAsync(cancellationToken);

        var items = page
            .Select(video => new VideoDto(
                video.Id,
                video.FileName,
                video.Status,
                video.RejectionReason,
                video.DeclaredSize,
                video.Size,
                MediaMetadataDto.From(video.Metadata),
                video.CreatedAt,
                video.ConfirmedAt))
            .ToList();

        return new ListVideosResponse(items, request.Page, request.PageSize, totalCount);
    }
}

public static class ListVideosEndpoint
{
    public static void Map(IEndpointRouteBuilder videos) =>
        videos.MapGet("/", async (
                [AsParameters] ListVideosRequest request,
                ClaimsPrincipal user,
                ListVideosHandler handler,
                CancellationToken cancellationToken) =>
            {
                var result = await handler.HandleAsync(user.GetUserId(), request, cancellationToken);
                return result.ToHttpResult(TypedResults.Ok);
            })
            .WithValidation<ListVideosRequest>()
            .WithName("ListVideos")
            .WithSummary("List Videos")
            .WithDescription(
                $"Returns a page of the User's Videos, newest first, with the total count. "
                + $"Page size defaults to {ListVideosRequest.DefaultPageSize} and is at most {ListVideosRequest.MaxPageSize}.")
            .Produces<ListVideosResponse>();
}
