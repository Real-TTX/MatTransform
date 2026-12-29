using MatTransform.Core.Deliveries;
using MatTransform.Core.Profiles;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Jobs;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Deliveries;

/// <summary>The lists of a supplier that wait for somebody while the profile gets a new version.</summary>
internal static class OpenDeliveries
{
    /// <summary>
    /// They show what the old version made of them, and one that could not go out may be possible now. They are calculated by hand, so none of them goes out by itself. One that somebody holds at
    /// this moment is left out: its own job sees the new version.
    /// </summary>
    /// <param name="number">The new version. The caller holds the profile.</param>
    /// <param name="own">The list it was made with; it goes its own way.</param>
    /// <param name="still">Which of the answers that were given to a list still count.</param>
    public static async Task CalculateAsync(AppDbContext db, JobQueue jobs, SupplierProfile profile, int number, string language, long? own, Func<IReadOnlyList<ColumnAnswer>, IReadOnlyList<ColumnAnswer>> still, CancellationToken cancel)
    {
        var waiting = await db.Deliveries.FromSql($"""
            select *, xmin from "Delivery" where "ProfileId" = {profile.Id} and "Id" is distinct from {own}
            and ("State" in ({DeliveryState.Question}, {DeliveryState.Check}, {DeliveryState.Failed}) or "State" = {DeliveryState.Done} and "RunId" <> "WrittenRunId") order by "Id" for update skip locked
            """).ToListAsync(cancel);
        foreach (var delivery in waiting.Where(delivery => delivery.Reason?.Trouble != FileTrouble.TooLargeForServer)) // that one would only bring the program down again
        {
            (delivery.State, delivery.Reason, delivery.Answers) = (DeliveryState.Calculating, null, delivery.Answers.Count == 0 ? delivery.Answers : still(delivery.Answers));
            jobs.AddRun(delivery.Id, RunOrder.Judge(language, number - 1));
        }
    }
}
