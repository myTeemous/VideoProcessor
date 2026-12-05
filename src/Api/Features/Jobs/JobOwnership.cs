using VideoProcessor.Core.Data;
using VideoProcessor.Core.Domain;

namespace VideoProcessor.Api.Features.Jobs;

/// <summary>
/// Which Jobs a User may see. Shared because every Jobs endpoint must apply the same ownership rule.
/// </summary>
internal static class JobOwnership
{
    /// <summary>The User's Jobs: a Job belongs to the User who owns its Video.</summary>
    public static IQueryable<Job> JobsOwnedBy(this AppDbContext db, string userId) =>
        db.Jobs.Where(j => db.Videos.Any(v => v.Id == j.VideoId && v.UserId == userId));
}
