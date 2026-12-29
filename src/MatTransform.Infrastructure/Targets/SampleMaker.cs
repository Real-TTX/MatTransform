using MatTransform.Core.Log;
using MatTransform.Core.Seed;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Log;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Targets;

/// <summary>Gives a new installation something to look at. Only once: whoever deletes the sample does not get it again.</summary>
public sealed class SampleMaker(AppDbContext db, LogWriter log)
{
    /// <summary>For an installation that is older than the sample.</summary>
    public async Task MakeMissingAsync(CancellationToken cancel = default)
    {
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        if (await db.Accounts.OrderBy(x => x.Id).Select(x => x.Language).FirstOrDefaultAsync(cancel) is { } language) // who is the first one decides about the language
        {
            await MakeAsync(language, cancel);
        }

        await work.CommitAsync(CancellationToken.None);
    }

    /// <summary>The caller has begun a transaction. Two programs that start at the same time wait for each other here.</summary>
    internal async Task MakeAsync(string language, CancellationToken cancel)
    {
        var setting = await db.Settings.FromSql($"""select *, xmin from "Setting" for update""").SingleAsync(cancel);
        if (setting.Seeded)
        {
            return;
        }

        var target = db.Targets.Add(SampleTarget.Target(language)).Entity;
        await db.SaveChangesAsync(cancel);
        foreach (var output in SampleTarget.Outputs(language, target))
        {
            output.TargetId = target.Id;
            db.Outputs.Add(output);
        }

        db.Rules.AddRange(SampleTarget.Rules(language, target));
        setting.Seeded = true;
        log.Add(LogAction.SampleMade, Severity.Info, null, target.Name);
        await db.SaveChangesAsync(cancel);
    }
}
