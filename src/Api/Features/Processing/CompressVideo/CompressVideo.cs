using System.Security.Claims;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using VideoProcessor.Api.Common;
using VideoProcessor.Api.Features.Jobs;
using VideoProcessor.Core.Data;
using VideoProcessor.Core.Domain;

namespace VideoProcessor.Api.Features.Processing.CompressVideo;

/// <param name="Crf">
/// The constant rate factor, 18 to 35: lower keeps more quality in a larger file. 18 looks close to the original; each
/// step of 6 roughly halves the size.
/// </param>
/// <param name="Preset">
/// The x264 encoding preset: ultrafast, superfast, veryfast, faster, fast, medium, slow, slower or veryslow. Slower
/// presets take longer to make a smaller file at the same quality.
/// </param>
public sealed record CompressVideoRequest(int? Crf, string? Preset);

internal sealed class CompressVideoRequestValidator : AbstractValidator<CompressVideoRequest>
{
    public CompressVideoRequestValidator()
    {
        // One rule per field, so a missing value gets one message, not two.
        RuleFor(r => r.Crf)
            .Must(CompressSettings.IsAllowedCrf)
            .WithMessage(CompressSettings.CrfMessage);

        RuleFor(r => r.Preset)
            .Must(p => CompressSettings.TryGetPreset(p, out _))
            .WithMessage(CompressSettings.PresetMessage);
    }
}

/// <summary>The CRFs and presets Compress accepts.</summary>
internal static class CompressSettings
{
    public const int MinCrf = 18;
    public const int MaxCrf = 35;

    public static readonly string CrfMessage = $"'Crf' must be between {MinCrf} and {MaxCrf}.";

    // Keyed by each preset's x264 name, not parsed with Enum.TryParse, which would also accept "5".
    private static readonly Dictionary<string, EncodingPreset> PresetsByName =
        Enum.GetValues<EncodingPreset>().ToDictionary(p => p.ToString().ToLowerInvariant(), StringComparer.OrdinalIgnoreCase);

    public static readonly string PresetMessage =
        $"'Preset' must be one of: {string.Join(", ", PresetsByName.Keys)}.";

    public static bool IsAllowedCrf(int? crf) => crf is >= MinCrf and <= MaxCrf;

    public static bool TryGetPreset(string? name, out EncodingPreset preset)
    {
        preset = default;
        return name is not null && PresetsByName.TryGetValue(name, out preset);
    }
}

/// <summary>Creates a Pending Compress Job, which the Worker runs later.</summary>
public sealed class CompressVideoHandler(AppDbContext db, TimeProvider time)
{
    public async Task<Result<JobDto>> HandleAsync(
        string userId,
        Guid videoId,
        CompressVideoRequest request,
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

        // The endpoint's validator has already rejected these; this guards any other caller.
        if (request.Crf is not { } crf || !CompressSettings.IsAllowedCrf(crf))
        {
            return Error.Validation("job.crf_out_of_range", CompressSettings.CrfMessage, field: "crf");
        }

        if (!CompressSettings.TryGetPreset(request.Preset, out var preset))
        {
            return Error.Validation("job.preset_unsupported", CompressSettings.PresetMessage, field: "preset");
        }

        var job = Job.Submit(video.Id, new CompressParameters(crf, preset), time.GetUtcNow());
        db.Jobs.Add(job);
        await db.SaveChangesAsync(cancellationToken);

        return JobDto.From(job);
    }
}

public static class CompressVideoEndpoint
{
    public static void Map(IEndpointRouteBuilder videos) =>
        videos.MapPost("/{id:guid}/compress", async (
                Guid id,
                CompressVideoRequest request,
                ClaimsPrincipal user,
                CompressVideoHandler handler,
                CancellationToken cancellationToken) =>
            {
                var result = await handler.HandleAsync(user.GetUserId(), id, request, cancellationToken);
                return result.ToHttpResult(job => TypedResults.Accepted($"/jobs/{job.Id}", job));
            })
            .WithName("CompressVideo")
            .WithSummary("Compress a video")
            .WithDescription(
                "Creates a Pending Job that re-encodes a whole Ready Video as an MP4 (H.264 video, AAC audio) at the "
                + "chosen CRF (18 to 35; lower keeps more quality in a larger file) and x264 preset (ultrafast to "
                + "veryslow; slower makes a smaller file at the same quality). Odd widths and heights are rounded "
                + "down to even. A low CRF on an already small Video can make an Output larger than the Video. Poll "
                + "the Job until it is Completed, then download its Output.")
            .WithValidation<CompressVideoRequest>()
            .Produces<JobDto>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
}
