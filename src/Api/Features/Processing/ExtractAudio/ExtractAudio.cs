using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using VideoProcessor.Api.Common;
using VideoProcessor.Api.Features.Jobs;
using VideoProcessor.Core.Data;
using VideoProcessor.Core.Domain;

namespace VideoProcessor.Api.Features.Processing.ExtractAudio;

/// <summary>Creates a Pending Audio extraction Job, which the Worker runs later.</summary>
public sealed class ExtractAudioHandler(AppDbContext db, TimeProvider time)
{
    public async Task<Result<JobDto>> HandleAsync(string userId, Guid videoId, CancellationToken cancellationToken)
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

        // A Ready Video always has metadata. The request has no fields, so the error is keyed by the Video itself:
        // clients still get the ValidationProblem shape every other 400 has (ADR-0006).
        if (!video.Metadata!.HasAudio)
        {
            return Error.Validation(
                "video.no_audio", $"Video {videoId} has no audio stream to extract.", field: "video");
        }

        var job = Job.Submit(video.Id, new AudioExtractionParameters(), time.GetUtcNow());
        db.Jobs.Add(job);
        await db.SaveChangesAsync(cancellationToken);

        return JobDto.From(job);
    }
}

public static class ExtractAudioEndpoint
{
    public static void Map(IEndpointRouteBuilder videos) =>
        videos.MapPost("/{id:guid}/audio", async (
                Guid id,
                ClaimsPrincipal user,
                ExtractAudioHandler handler,
                CancellationToken cancellationToken) =>
            {
                var result = await handler.HandleAsync(user.GetUserId(), id, cancellationToken);
                return result.ToHttpResult(job => TypedResults.Accepted($"/jobs/{job.Id}", job));
            })
            .WithName("ExtractAudio")
            .WithSummary("Extract a video's audio")
            .WithDescription(
                "Creates a Pending Job that writes the first audio stream of a Ready Video as an MP3 at 192 kbps (lower "
                + "for audio sampled too slowly to carry it, such as 8 kHz voice recordings). "
                + "Takes no request body. A Video without an audio stream is refused. Poll the Job until it is "
                + "Completed, then download its Output.")
            .Produces<JobDto>(StatusCodes.Status202Accepted)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
}
