using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using VideoProcessor.Api.Common;
using VideoProcessor.Core.Data;
using VideoProcessor.Core.Domain;

namespace VideoProcessor.Api.Features.Jobs.GetJob;

public sealed class GetJobHandler(AppDbContext db)
{
    public async Task<Result<JobDto>> HandleAsync(string userId, Guid jobId, CancellationToken cancellationToken)
    {
        // A Job belongs to the User who owns its Video.
        var job = await db.Jobs
            .AsNoTracking()
            .SingleOrDefaultAsync(
                j => j.Id == jobId && db.Videos.Any(v => v.Id == j.VideoId && v.UserId == userId),
                cancellationToken);

        return job is null
            ? Error.NotFound("job.not_found", $"Job {jobId} was not found.")
            : JobDto.From(job);
    }
}

public static class GetJobEndpoint
{
    public static void Map(IEndpointRouteBuilder jobs) =>
        jobs.MapGet("/{id:guid}", async (
                Guid id,
                ClaimsPrincipal user,
                GetJobHandler handler,
                CancellationToken cancellationToken) =>
            {
                var result = await handler.HandleAsync(user.GetUserId(), id, cancellationToken);
                return result.ToHttpResult(TypedResults.Ok);
            })
            .WithName("GetJob")
            .WithSummary("Get a Job")
            .WithDescription(
                "Returns one of the User's Jobs: its status, Operation, parameters and timestamps, the error message "
                + "when Failed and the Output when Completed.")
            .Produces<JobDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);
}
