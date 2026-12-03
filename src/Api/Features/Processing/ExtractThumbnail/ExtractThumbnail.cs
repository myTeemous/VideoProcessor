using System.Globalization;
using System.Security.Claims;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using VideoProcessor.Api.Common;
using VideoProcessor.Api.Features.Jobs;
using VideoProcessor.Core.Data;
using VideoProcessor.Core.Domain;

namespace VideoProcessor.Api.Features.Processing.ExtractThumbnail;

public sealed record ExtractThumbnailRequest(double TimestampSeconds);

internal sealed class ExtractThumbnailRequestValidator : AbstractValidator<ExtractThumbnailRequest>
{
    public ExtractThumbnailRequestValidator()
    {
        // The upper bound only keeps the value convertible to a TimeSpan; the handler checks it against the Video.
        RuleFor(r => r.TimestampSeconds).GreaterThanOrEqualTo(0).LessThan(int.MaxValue);
    }
}

/// <summary>Creates a Pending Thumbnail extraction Job, which the Worker runs later.</summary>
public sealed class ExtractThumbnailHandler(AppDbContext db, TimeProvider time)
{
    public async Task<Result<JobDto>> HandleAsync(
        string userId,
        Guid videoId,
        ExtractThumbnailRequest request,
        CancellationToken cancellationToken)
    {
        var video = await db.Videos
            .AsNoTracking()
            .SingleOrDefaultAsync(v => v.Id == videoId && v.UserId == userId, cancellationToken);
        if (video is null)
        {
            return Error.NotFound("video.not_found", $"Video {videoId} was not found.");
        }

        if (video.Status != VideoStatus.Ready)
        {
            return Error.Conflict("video.not_ready", $"Video {videoId} is {video.Status}, not Ready.");
        }

        // A Video whose container reports no duration can't be checked here; FFmpeg then decides.
        var timestamp = TimeSpan.FromSeconds(request.TimestampSeconds);
        if (video.Metadata?.Duration is { } duration && timestamp >= duration)
        {
            return Error.Validation(
                "job.timestamp_out_of_range",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"'Timestamp Seconds' must be less than the Video's duration of {duration.TotalSeconds} seconds."),
                field: "timestampSeconds");
        }

        var job = Job.Submit(video.Id, new ThumbnailParameters(timestamp), time.GetUtcNow());
        db.Jobs.Add(job);
        await db.SaveChangesAsync(cancellationToken);

        return JobDto.From(job);
    }
}

public static class ExtractThumbnailEndpoint
{
    public static void Map(IEndpointRouteBuilder videos) =>
        videos.MapPost("/{id:guid}/thumbnail", async (
                Guid id,
                ExtractThumbnailRequest request,
                ClaimsPrincipal user,
                ExtractThumbnailHandler handler,
                CancellationToken cancellationToken) =>
            {
                var result = await handler.HandleAsync(user.GetUserId(), id, request, cancellationToken);
                return result.ToHttpResult(job => TypedResults.Accepted($"/jobs/{job.Id}", job));
            })
            .WithName("ExtractThumbnail")
            .WithSummary("Extract a thumbnail")
            .WithDescription(
                "Creates a Pending Job that extracts one JPEG frame at the given timestamp of a Ready Video. "
                + "Poll the Job until it is Completed, then download its Output.")
            .WithValidation<ExtractThumbnailRequest>()
            .Produces<JobDto>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
}
