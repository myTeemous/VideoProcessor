using System.Globalization;
using System.Security.Claims;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using VideoProcessor.Api.Common;
using VideoProcessor.Api.Features.Jobs;
using VideoProcessor.Core.Data;
using VideoProcessor.Core.Domain;

namespace VideoProcessor.Api.Features.Processing.TrimVideo;

public sealed record TrimVideoRequest(double StartSeconds, double EndSeconds);

internal sealed class TrimVideoRequestValidator : AbstractValidator<TrimVideoRequest>
{
    public TrimVideoRequestValidator()
    {
        // The upper bounds only keep the values convertible to a TimeSpan; the handler checks end against the Video.
        RuleFor(r => r.StartSeconds).GreaterThanOrEqualTo(0).LessThan(int.MaxValue);
        RuleFor(r => r.EndSeconds).GreaterThan(r => r.StartSeconds).LessThan(int.MaxValue);
    }
}

/// <summary>Creates a Pending Trim Job, which the Worker runs later.</summary>
public sealed class TrimVideoHandler(AppDbContext db, TimeProvider time)
{
    public async Task<Result<JobDto>> HandleAsync(
        string userId,
        Guid videoId,
        TrimVideoRequest request,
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

        // A Ready Video always has metadata. Its container comes from the upload allow-list, which an operator can
        // widen beyond the containers Trim knows how to write.
        var metadata = video.Metadata!;
        var containers = Enum.GetValues<Container>()
            .Where(c => string.Equals(c.ToString(), metadata.Container, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (containers is not [var container])
        {
            return Error.Conflict(
                "video.container_unsupported", $"Trim can't write the Video's container, {metadata.Container}.");
        }

        // A Video whose container reports no duration can't be checked here; FFmpeg then decides.
        var end = TimeSpan.FromSeconds(request.EndSeconds);
        if (metadata.Duration is { } duration && end > duration)
        {
            return Error.Validation(
                "job.end_out_of_range",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"'End Seconds' must be no later than the Video's duration of {duration.TotalSeconds} seconds."),
                field: "endSeconds");
        }

        var parameters = new TrimParameters(TimeSpan.FromSeconds(request.StartSeconds), end, container);
        var job = Job.Submit(video.Id, parameters, time.GetUtcNow());
        db.Jobs.Add(job);
        await db.SaveChangesAsync(cancellationToken);

        return JobDto.From(job);
    }
}

public static class TrimVideoEndpoint
{
    public static void Map(IEndpointRouteBuilder videos) =>
        videos.MapPost("/{id:guid}/trim", async (
                Guid id,
                TrimVideoRequest request,
                ClaimsPrincipal user,
                TrimVideoHandler handler,
                CancellationToken cancellationToken) =>
            {
                var result = await handler.HandleAsync(user.GetUserId(), id, request, cancellationToken);
                return result.ToHttpResult(job => TypedResults.Accepted($"/jobs/{job.Id}", job));
            })
            .WithName("TrimVideo")
            .WithSummary("Trim a video")
            .WithDescription(
                "Creates a Pending Job that cuts a Ready Video from the start to the end timestamp. The cut is "
                + "frame-accurate (the video is re-encoded) and the Output keeps the Video's container. "
                + "Poll the Job until it is Completed, then download its Output.")
            .WithValidation<TrimVideoRequest>()
            .Produces<JobDto>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
}
