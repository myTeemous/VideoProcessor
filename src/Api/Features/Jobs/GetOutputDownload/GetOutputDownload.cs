using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VideoProcessor.Api.Common;
using VideoProcessor.Core.Data;
using VideoProcessor.Core.Domain;
using VideoProcessor.Core.Infrastructure.Storage;

namespace VideoProcessor.Api.Features.Jobs.GetOutputDownload;

public sealed record GetOutputDownloadResponse(Uri Url, DateTimeOffset ExpiresAt);

public sealed class GetOutputDownloadHandler(
    AppDbContext db,
    OutputStorage storage,
    IOptions<DownloadOptions> options,
    TimeProvider time)
{
    public async Task<Result<GetOutputDownloadResponse>> HandleAsync(
        string userId,
        Guid jobId,
        CancellationToken cancellationToken)
    {
        var job = await db.Jobs
            .AsNoTracking()
            .SingleOrDefaultAsync(
                j => j.Id == jobId && db.Videos.Any(v => v.Id == j.VideoId && v.UserId == userId),
                cancellationToken);

        if (job is null)
        {
            return Error.NotFound("job.not_found", $"Job {jobId} was not found.");
        }

        if (job is not { Status: JobStatus.Completed, Output: { } output })
        {
            return Error.Conflict("job.not_completed", $"Job {jobId} is {job.Status}, not Completed.");
        }

        var expiresAt = time.GetUtcNow().Add(options.Value.UrlLifetime);
        return new GetOutputDownloadResponse(storage.GetReadUrl(output.BlobName, expiresAt), expiresAt);
    }
}

public static class GetOutputDownloadEndpoint
{
    public static void Map(IEndpointRouteBuilder jobs) =>
        jobs.MapGet("/{id:guid}/output/download", async (
                Guid id,
                ClaimsPrincipal user,
                GetOutputDownloadHandler handler,
                CancellationToken cancellationToken) =>
            {
                var result = await handler.HandleAsync(user.GetUserId(), id, cancellationToken);
                return result.ToHttpResult(TypedResults.Ok);
            })
            .WithName("GetOutputDownload")
            .WithSummary("Get an Output's download link")
            .WithDescription("Returns a short-lived, read-only URL for the Output of a Completed Job.")
            .Produces<GetOutputDownloadResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
}
