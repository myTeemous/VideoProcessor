using System.Security.Claims;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using VideoProcessor.Api.Common;
using VideoProcessor.Api.Features.Jobs;
using VideoProcessor.Core.Data;
using VideoProcessor.Core.Domain;

namespace VideoProcessor.Api.Features.Processing.ResizeVideo;

/// <param name="Height">The target height in pixels: 2160, 1440, 1080, 720, 480 or 360.</param>
public sealed record ResizeVideoRequest(int? Height);

internal sealed class ResizeVideoRequestValidator : AbstractValidator<ResizeVideoRequest>
{
    public ResizeVideoRequestValidator()
    {
        // One rule, so a missing height gets one message, not two.
        RuleFor(r => r.Height)
            .Must(h => h is { } height && ResizeHeights.Allowed.Contains(height))
            .WithMessage($"'Height' must be one of: {string.Join(", ", ResizeHeights.Allowed)}.");
    }
}

/// <summary>The heights, in pixels, a Video can be resized to.</summary>
internal static class ResizeHeights
{
    public static readonly IReadOnlyList<int> Allowed = [2160, 1440, 1080, 720, 480, 360];
}

/// <summary>Creates a Pending Resize Job, which the Worker runs later.</summary>
public sealed class ResizeVideoHandler(AppDbContext db, TimeProvider time)
{
    public async Task<Result<JobDto>> HandleAsync(
        string userId,
        Guid videoId,
        ResizeVideoRequest request,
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

        // A Ready Video always has metadata with a video stream. Its container comes from the upload allow-list,
        // which an operator can widen beyond the containers Resize knows how to write.
        var metadata = video.Metadata!;
        if (!VideoContainer.TryFrom(metadata.Container, out var container))
        {
            return Error.Conflict(
                "video.container_unsupported", $"Resize can't write the Video's container, {metadata.Container}.");
        }

        if (metadata is not { Width: { } videoWidth and > 0, Height: { } videoHeight and > 0 })
        {
            return Error.Conflict("video.dimensions_unknown", $"Video {videoId} has no known width and height.");
        }

        // The endpoint's validator has already rejected other heights; this guards any other caller.
        if (request.Height is not { } height || !ResizeHeights.Allowed.Contains(height))
        {
            return Error.Validation(
                "job.height_unsupported",
                $"'Height' must be one of: {string.Join(", ", ResizeHeights.Allowed)}.",
                field: "height");
        }

        if (height > videoHeight)
        {
            return Error.Validation(
                "job.upscale_refused",
                $"'Height' must be no more than the Video's height of {videoHeight}; Resize doesn't upscale.",
                field: "height");
        }

        var parameters = new ResizeParameters(ResizeWidth.For(videoWidth, videoHeight, height), height, container);
        var job = Job.Submit(video.Id, parameters, time.GetUtcNow());
        db.Jobs.Add(job);
        await db.SaveChangesAsync(cancellationToken);

        return JobDto.From(job);
    }
}

/// <summary>The width a Resize writes, which keeps the Video's aspect ratio at the target height.</summary>
public static class ResizeWidth
{
    /// <summary>
    /// The width that keeps <paramref name="videoWidth"/> : <paramref name="videoHeight"/> at
    /// <paramref name="targetHeight"/>, rounded to the nearest even number, because H.264 and VP9 in 4:2:0 need even
    /// dimensions. Never less than 2.
    /// </summary>
    public static int For(int videoWidth, int videoHeight, int targetHeight)
    {
        var exact = (double)videoWidth * targetHeight / videoHeight;
        var even = (int)Math.Round(exact / 2, MidpointRounding.AwayFromZero) * 2;
        return Math.Max(even, 2);
    }
}

public static class ResizeVideoEndpoint
{
    public static void Map(IEndpointRouteBuilder videos) =>
        videos.MapPost("/{id:guid}/resize", async (
                Guid id,
                ResizeVideoRequest request,
                ClaimsPrincipal user,
                ResizeVideoHandler handler,
                CancellationToken cancellationToken) =>
            {
                var result = await handler.HandleAsync(user.GetUserId(), id, request, cancellationToken);
                return result.ToHttpResult(job => TypedResults.Accepted($"/jobs/{job.Id}", job));
            })
            .WithName("ResizeVideo")
            .WithSummary("Resize a video")
            .WithDescription(
                "Creates a Pending Job that scales a whole Ready Video to the target height (2160, 1440, 1080, 720, "
                + "480 or 360) with the width that keeps its aspect ratio, rounded to an even number. A height above "
                + "the Video's own is refused: Resize doesn't upscale. The Output keeps the Video's container. Poll the "
                + "Job until it is Completed, then download its Output.")
            .WithValidation<ResizeVideoRequest>()
            .Produces<JobDto>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
}
