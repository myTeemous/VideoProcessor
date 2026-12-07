using System.Security.Claims;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using VideoProcessor.Api.Common;
using VideoProcessor.Api.Features.Jobs;
using VideoProcessor.Core.Data;
using VideoProcessor.Core.Domain;

namespace VideoProcessor.Api.Features.Processing.ConvertVideo;

/// <param name="Container">The target container: <c>mp4</c> or <c>webm</c>.</param>
public sealed record ConvertVideoRequest(string? Container);

internal sealed class ConvertVideoRequestValidator : AbstractValidator<ConvertVideoRequest>
{
    public ConvertVideoRequestValidator()
    {
        // One rule, so a missing or empty container gets one message, not two.
        RuleFor(r => r.Container)
            .Must(c => ConvertTargets.TryGet(c, out _))
            .WithMessage($"'Container' must be one of: {string.Join(", ", ConvertTargets.Names)}.");
    }
}

/// <summary>The containers Convert writes, by the name a request gives them.</summary>
internal static class ConvertTargets
{
    // Named explicitly, not parsed with Enum.TryParse, which would also accept "0" and the containers Convert
    // doesn't write.
    private static readonly Dictionary<string, Container> ByName = new(StringComparer.OrdinalIgnoreCase)
    {
        ["mp4"] = Container.Mp4,
        ["webm"] = Container.Webm,
    };

    public static IEnumerable<string> Names => ByName.Keys;

    public static bool TryGet(string? name, out Container container)
    {
        container = default;
        return name is not null && ByName.TryGetValue(name, out container);
    }
}

/// <summary>Creates a Pending Convert Job, which the Worker runs later.</summary>
public sealed class ConvertVideoHandler(AppDbContext db, TimeProvider time)
{
    public async Task<Result<JobDto>> HandleAsync(
        string userId,
        Guid videoId,
        ConvertVideoRequest request,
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

        // The endpoint's validator has already rejected other names; this guards any other caller.
        if (!ConvertTargets.TryGet(request.Container, out var container))
        {
            return Error.Validation(
                "job.container_unsupported",
                $"'Container' must be one of: {string.Join(", ", ConvertTargets.Names)}.",
                field: "container");
        }

        var job = Job.Submit(video.Id, new ConvertParameters(container), time.GetUtcNow());
        db.Jobs.Add(job);
        await db.SaveChangesAsync(cancellationToken);

        return JobDto.From(job);
    }
}

public static class ConvertVideoEndpoint
{
    public static void Map(IEndpointRouteBuilder videos) =>
        videos.MapPost("/{id:guid}/convert", async (
                Guid id,
                ConvertVideoRequest request,
                ClaimsPrincipal user,
                ConvertVideoHandler handler,
                CancellationToken cancellationToken) =>
            {
                var result = await handler.HandleAsync(user.GetUserId(), id, request, cancellationToken);
                return result.ToHttpResult(job => TypedResults.Accepted($"/jobs/{job.Id}", job));
            })
            .WithName("ConvertVideo")
            .WithSummary("Convert a video")
            .WithDescription(
                "Creates a Pending Job that re-encodes a whole Ready Video into another container: mp4 (H.264 video, "
                + "AAC audio) or webm (VP9 video, Opus audio). Poll the Job until it is Completed, then download its "
                + "Output.")
            .WithValidation<ConvertVideoRequest>()
            .Produces<JobDto>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
}
