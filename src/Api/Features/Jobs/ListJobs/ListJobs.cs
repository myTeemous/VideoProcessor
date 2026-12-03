using System.Security.Claims;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using VideoProcessor.Api.Common;
using VideoProcessor.Core.Data;
using VideoProcessor.Core.Domain;

namespace VideoProcessor.Api.Features.Jobs.ListJobs;

/// <summary>
/// Which page of the User's Jobs to return, optionally only one Video's and only those with one status; pages
/// start at 1.
/// </summary>
public sealed record ListJobsRequest(
    int Page = 1,
    int PageSize = ListJobsRequest.DefaultPageSize,
    Guid? VideoId = null,
    JobStatus? Status = null)
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;
    public const int MaxPage = int.MaxValue / MaxPageSize;
}

internal sealed class ListJobsRequestValidator : AbstractValidator<ListJobsRequest>
{
    public ListJobsRequestValidator()
    {
        // The upper bound keeps the number of Jobs skipped within an int.
        RuleFor(r => r.Page).InclusiveBetween(1, ListJobsRequest.MaxPage);
        RuleFor(r => r.PageSize).InclusiveBetween(1, ListJobsRequest.MaxPageSize);

        // Enum binding accepts any number, not only the defined statuses.
        RuleFor(r => r.Status).IsInEnum();
    }
}

public sealed record ListJobsResponse(IReadOnlyList<JobDto> Items, int Page, int PageSize, int TotalCount);

public sealed class ListJobsHandler(AppDbContext db)
{
    public async Task<Result<ListJobsResponse>> HandleAsync(
        string userId,
        ListJobsRequest request,
        CancellationToken cancellationToken)
    {
        // A Job belongs to the User who owns its Video.
        var jobs = db.Jobs
            .AsNoTracking()
            .Where(j => db.Videos.Any(v => v.Id == j.VideoId && v.UserId == userId));

        if (request.VideoId is { } videoId)
        {
            // Another User's Video matches none of this User's Jobs, so it gives an empty page rather than a 404.
            jobs = jobs.Where(j => j.VideoId == videoId);
        }

        if (request.Status is { } status)
        {
            jobs = jobs.Where(j => j.Status == status);
        }

        var totalCount = await jobs.CountAsync(cancellationToken);
        var page = await jobs
            .OrderByDescending(j => j.CreatedAt)
            .ThenByDescending(j => j.Id)
            .Skip((request.Page - 1) * request.PageSize)
            .Take(request.PageSize)
            .ToListAsync(cancellationToken);

        return new ListJobsResponse(page.Select(JobDto.From).ToList(), request.Page, request.PageSize, totalCount);
    }
}

public static class ListJobsEndpoint
{
    public static void Map(IEndpointRouteBuilder jobs) =>
        jobs.MapGet("/", async (
                [AsParameters] ListJobsRequest request,
                ClaimsPrincipal user,
                ListJobsHandler handler,
                CancellationToken cancellationToken) =>
            {
                var result = await handler.HandleAsync(user.GetUserId(), request, cancellationToken);
                return result.ToHttpResult(TypedResults.Ok);
            })
            .WithValidation<ListJobsRequest>()
            .WithName("ListJobs")
            .WithSummary("List Jobs")
            .WithDescription(
                $"Returns a page of the User's Jobs, newest first, with the total count, optionally only one Video's "
                + $"and only those with one status. Another User's Video id gives an empty page. Page size defaults to {ListJobsRequest.DefaultPageSize} and is at most {ListJobsRequest.MaxPageSize}.")
            .Produces<ListJobsResponse>();
}
