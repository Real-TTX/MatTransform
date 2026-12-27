using System.Globalization;
using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Backup;
using MatTransform.Core.Log;
using MatTransform.Core.Rights;
using MatTransform.Core.Settings;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Log;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Backup;

/// <summary>What the page about backups shows.</summary>
/// <param name="Failure">Nothing when the last one was made.</param>
public sealed record BackupView(IReadOnlyList<BackupLine> Backups, BackupFailure? Failure, int KeepDeliveries);

/// <summary>The last backup could not be made.</summary>
/// <param name="At">When that was, in UTC.</param>
public sealed record BackupFailure(DateTime At, string Reason);

/// <summary>The backups and how long deliveries stay.</summary>
public sealed class BackupService(AppDbContext db, BackupStore store, BackupMaker maker, InstallationReader installation, LogWriter log)
{
    public async Task<BackupView> ViewAsync(Person actor, CancellationToken cancel = default)
    {
        Check(actor);
        return new BackupView(store.List(), await FailureAsync(actor, cancel), await db.Settings.Select(x => x.KeepDeliveries).SingleAsync(cancel));
    }

    /// <summary>Whether somebody has to look after the backups. The last one counts, whoever has made it.</summary>
    public async Task<BackupFailure?> FailureAsync(Person actor, CancellationToken cancel = default)
    {
        Check(actor);
        var last = await db.Log.AsNoTracking().Where(x => x.Action == LogAction.BackupMade || x.Action == LogAction.BackupFailed).OrderByDescending(x => x.Id).FirstOrDefaultAsync(cancel);
        return last is not { Action: LogAction.BackupFailed } ? null : new BackupFailure(last.CreateDate, TextCatalog.Get(actor.Language, "BackupTrouble." + last.Values[0]));
    }

    /// <summary>Makes one now.</summary>
    /// <exception cref="RuleException">That did not work. It is written down as well.</exception>
    public async Task MakeAsync(Person actor, CancellationToken cancel = default)
    {
        Check(actor);
        try
        {
            await maker.MakeAsync(BackupOccasion.Manual, actor, cancel);
        }
        catch (BackupException ex)
        {
            log.Add(LogAction.BackupFailed, Severity.Error, actor, ex.Trouble.ToString());
            await db.SaveChangesAsync(CancellationToken.None);
            throw new RuleException("Rule.BackupFailed", null, TextCatalog.Get(actor.Language, "BackupTrouble." + ex.Trouble));
        }
    }

    /// <summary>The caller closes it.</summary>
    /// <exception cref="NotFoundException">There is none of this name.</exception>
    public Stream Open(Person actor, string name)
    {
        Check(actor);
        return store.Open(name);
    }

    /// <exception cref="NotFoundException">There is none of this name.</exception>
    public async Task DeleteAsync(Person actor, string name, CancellationToken cancel = default)
    {
        Check(actor);
        await StillAllowed.DemandAsync(db, actor, Right.Manage, cancel);
        store.Delete(name);
        log.Add(LogAction.BackupDeleted, Severity.Info, actor, name);
        await db.SaveChangesAsync(CancellationToken.None);
    }

    /// <summary>How many finished deliveries stay for each supplier.</summary>
    /// <param name="number">One of <see cref="Setting.KeepChoices"/>.</param>
    /// <exception cref="RuleException">It is none of them.</exception>
    public async Task SaveKeepAsync(Person actor, int number, CancellationToken cancel = default)
    {
        Check(actor);
        if (!Setting.KeepChoices.Contains(number))
        {
            throw new RuleException("Rule.Keep", "Keep");
        }

        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var setting = await db.Settings.FromSql($"""select *, xmin from "Setting" for update""").SingleAsync(cancel);
        await StillAllowed.DemandAsync(db, actor, Right.Manage, cancel);
        if (setting.KeepDeliveries != number)
        {
            setting.KeepDeliveries = number;
            log.Add(LogAction.KeepChanged, Severity.Info, actor, number.ToString(CultureInfo.InvariantCulture));
            await db.SaveChangesAsync(cancel);
        }

        await work.CommitAsync(CancellationToken.None);
    }

    /// <summary>One profile as a file, with what it needs.</summary>
    /// <returns>The name of the supplier and the file.</returns>
    /// <exception cref="NotFoundException">There is no such profile.</exception>
    public async Task<(string Supplier, byte[] File)> ProfileAsync(Person actor, long id, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.EditProfiles);
        if (!await db.Profiles.AnyAsync(x => x.Id == id, cancel))
        {
            throw new NotFoundException();
        }

        var profile = await installation.ProfileAsync(id, 1, cancel);
        using var file = new MemoryStream();
        using (var writer = new BackupWriter(file, ProfileFile.Of(await installation.HeadAsync(cancel), profile)))
        {
            writer.Finish();
        }

        log.AddProfile(LogAction.ProfileDownloaded, actor, null, id, profile.Name);
        await db.SaveChangesAsync(cancel);
        return (profile.Name, file.ToArray());
    }

    private static void Check(Person actor)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.Manage);
    }
}
