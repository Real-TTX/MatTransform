using System.Globalization;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Log;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Files;
using MatTransform.Infrastructure.Log;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Housekeeping;

/// <summary>
/// Deletes old deliveries. Of each supplier the newest finished ones stay, as many as the settings say, also when its profile is gone. A delivery stays when it waits for somebody or somebody makes
/// a profile with it, and so do the last two that went out with the profile: the next list is compared with the newer one, and that one with the other when it is calculated anew.
/// </summary>
public sealed class DeliveryClearer(AppDbContext db, FileStore store, OpenFiles open, LogWriter log, TimeProvider clock)
{
    /// <summary>So many are deleted at once. Meanwhile their suppliers are held.</summary>
    private const int Some = 200;

    /// <summary>How long a file stays that nobody could read.</summary>
    private static readonly TimeSpan Unreadable = TimeSpan.FromDays(30);

    /// <summary>How many finished deliveries would go if so many stayed for each supplier.</summary>
    internal async Task<int> CountAsync(int keep, CancellationToken cancel) => (await OldAsync(keep, DateTime.UnixEpoch, null, cancel, int.MaxValue)).Count;

    /// <returns>How many are gone.</returns>
    internal async Task<int> ClearAsync(CancellationToken cancel)
    {
        var (keep, before, all) = (await db.Settings.Select(x => x.KeepDeliveries).SingleAsync(cancel), clock.GetUtcNow().UtcDateTime - Unreadable, 0);
        for (var gone = -1; gone != 0; all += gone)
        {
            gone = await ClearSomeAsync(keep, before, cancel);
        }

        if (all > 0)
        {
            log.Add(LogAction.DeliveriesCleared, Severity.Info, null, all.ToString(CultureInfo.InvariantCulture));
            await db.SaveChangesAsync(cancel);
        }

        return all;
    }

    private async Task<int> ClearSomeAsync(int keep, DateTime before, CancellationToken cancel)
    {
        var some = await OldAsync(keep, before, null, cancel);
        if (some.Count == 0)
        {
            return 0;
        }

        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var held = await db.Database.SqlQuery<long>($"""select "Id" as "Value" from "Delivery" where "Id" = any({some}) order by "Id" for update skip locked""").ToListAsync(cancel);
        await db.Database.ExecuteSqlAsync($"""select 1 from "SupplierProfile" where "Id" in (select "ProfileId" from "Delivery" where "Id" = any({held})) order by "Id" for update""", cancel);
        var old = await OldAsync(keep, before, held, cancel); // somebody may have deleted a newer one in the meantime
        await db.Database.ExecuteSqlAsync($"""
            insert into "PastList" ("ProfileId", "Sha256", "Prices", "At")
            select list."ProfileId", list."Sha256", (array_agg(run."Prices" order by run."EndedAt" desc))[1], max(run."EndedAt") from "Delivery" list join "DeliveryRun" run on run."Id" = list."WrittenRunId" join "ProfileVersion" version on version."Id" = run."VersionId" and version."ProfileId" = list."ProfileId"
            where list."Id" = any({old}) group by list."ProfileId", list."Sha256"
            on conflict ("ProfileId", "Sha256") do update set "Prices" = excluded."Prices", "At" = greatest("PastList"."At", excluded."At")
            """, cancel);
        await db.Deliveries.Where(x => old.Contains(x.Id)).ExecuteDeleteAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
        foreach (var id in old)
        {
            open.Forget(id);
            store.Delete(id);
        }

        return old.Count;
    }

    /// <param name="among">Only these; all when there are none.</param>
    /// <param name="most">No more than so many.</param>
    private Task<List<long>> OldAsync(int keep, DateTime before, IReadOnlyList<long>? among, CancellationToken cancel, int most = Some) => db.Database.SqlQuery<long>($"""
        select one."Id" as "Value" from (
          select list."Id", list."RunId" = list."WrittenRunId" as "Settled", version."Id" is not null as "Own",
            row_number() over (partition by list."ProfileId", case when list."ProfileId" is null then lower(list."Supplier") end order by run."EndedAt" desc, run."Id" desc) as "Place",
            row_number() over (partition by list."ProfileId", version."Id" is not null order by run."EndedAt" desc, run."Id" desc) as "OwnPlace"
          from "Delivery" list join "DeliveryRun" run on run."Id" = list."WrittenRunId" left join "ProfileVersion" version on version."Id" = run."VersionId" and version."ProfileId" = list."ProfileId"
          where list."State" = {DeliveryState.Done}) one
        where {keep} > 0 and one."Place" > {keep} and one."Settled" and not (one."Own" and one."OwnPlace" <= 2)
          and not exists (select 1 from "ProfileDraft" draft where draft."DeliveryId" = one."Id") and ({among == null} or one."Id" = any({among ?? new List<long>()}))
        union
        select list."Id" from "Delivery" list where list."State" = {DeliveryState.Unreadable} and list."CreateDate" < {before} and ({among == null} or list."Id" = any({among ?? new List<long>()}))
        order by "Value" limit {most}
        """).ToListAsync(cancel);
}
