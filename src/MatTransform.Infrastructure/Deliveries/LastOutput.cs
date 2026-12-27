using MatTransform.Core.Deliveries;
using MatTransform.Core.Log;
using MatTransform.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Deliveries;

/// <summary>What has gone out with a profile before: the next list is compared with it.</summary>
/// <param name="Run">The last run; nothing when no delivery is left that could be compared.</param>
/// <param name="IsFirst">Nothing has ever gone out with the profile.</param>
internal sealed record LastOutput(DeliveryRun? Run, bool IsFirst)
{
    /// <param name="delivery">The one that is being calculated. It is never compared with itself.</param>
    public static async Task<LastOutput> OfAsync(AppDbContext db, long profile, long delivery, CancellationToken cancel)
    {
        var id = await IdAsync(db, profile, delivery, cancel);
        var run = id is null ? null : await db.Runs.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancel);
        return new LastOutput(run, run is null && !await db.Log.AnyAsync(x => x.ProfileId == profile && x.Action == LogAction.FilesWritten, cancel));
    }

    /// <summary>The number of that run. Another one means that a list has gone out in the meantime.</summary>
    public static Task<long?> IdAsync(AppDbContext db, long profile, long delivery, CancellationToken cancel) =>
        db.Deliveries.Where(x => x.Id != delivery && x.WrittenRunId != null).Join(db.Runs, x => x.WrittenRunId, run => run.Id, (_, run) => new { run.Id, run.VersionId, run.EndedAt })
            .Where(run => db.Versions.Any(version => version.Id == run.VersionId && version.ProfileId == profile)).OrderByDescending(run => run.EndedAt).ThenByDescending(run => run.Id).Select(run => (long?)run.Id).FirstOrDefaultAsync(cancel);
}
