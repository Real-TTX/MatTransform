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
        Of(db, profile, delivery).OrderByDescending(run => run.EndedAt).ThenByDescending(run => run.Id).Select(run => (long?)run.Id).FirstOrDefaultAsync(cancel);

    /// <summary>In the last list nothing told the articles apart. As long as that is so no list can be compared, and none goes out by itself.</summary>
    public static async Task<bool> CannotCompareAsync(AppDbContext db, long profile, CancellationToken cancel) =>
        (await OfAsync(db, profile, 0, cancel)).Run is { Levels.Count: > 0, Articles.Key.Count: 0 };

    /// <summary>The runs of the lists that have gone out with the profile and still belong to it. One that somebody has given to another supplier was the wrong list, and nothing is measured by it.</summary>
    public static IQueryable<DeliveryRun> Of(AppDbContext db, long profile, long delivery) =>
        db.Runs.Where(run => db.Deliveries.Any(x => x.WrittenRunId == run.Id && x.ProfileId == profile && x.Id != delivery) && db.Versions.Any(version => version.Id == run.VersionId && version.ProfileId == profile));
}
