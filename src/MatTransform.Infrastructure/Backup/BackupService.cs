using System.Globalization;
using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Backup;
using MatTransform.Core.Log;
using MatTransform.Core.Rights;
using MatTransform.Core.Settings;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Housekeeping;
using MatTransform.Infrastructure.Log;
using MatTransform.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Backup;

/// <summary>What the page about backups shows.</summary>
/// <param name="Worry">Nothing when all is well.</param>
public sealed record BackupView(IReadOnlyList<BackupLine> Backups, BackupWorry? Worry, int KeepDeliveries);

/// <summary>What may be wrong with the backups, the worst first. Each has its sentence <c>BackupWorry.&lt;name&gt;</c>.</summary>
public enum BackupWorryKind
{
    /// <summary>Nobody can say which ones there are.</summary>
    Folder,

    /// <summary>The last one could not be made.</summary>
    Failed,

    /// <summary>There has been none for some nights.</summary>
    Old,

    /// <summary>A damaged profile is not in the last one.</summary>
    Without,

    /// <summary>The last one holds fewer versions than usual.</summary>
    Short,
}

/// <param name="At">When it failed, or when the last one of a night was made, in UTC; nothing when there is none.</param>
/// <param name="Text">Why it failed, the names of the profiles, or how many versions there are.</param>
public sealed record BackupWorry(BackupWorryKind Kind, DateTime? At = null, string Text = "")
{
    /// <summary>Somebody should do something about it.</summary>
    public bool IsUrgent => Kind != BackupWorryKind.Short;
}

/// <summary>The backups and how long deliveries stay.</summary>
public sealed class BackupService(AppDbContext db, BackupStore store, BackupMaker maker, InstallationReader installation, DeliveryClearer deliveries, LogWriter log, FixedSettings settings, TimeProvider clock)
{
    /// <summary>One night may be missed: the app was off, and it makes up for it. After two something is wrong.</summary>
    private static readonly TimeSpan Overdue = TimeSpan.FromDays(2);

    public async Task<BackupView> ViewAsync(Person actor, CancellationToken cancel = default)
    {
        Check(actor);
        return new BackupView(Files() ?? [], await WorryAsync(actor, cancel), await db.Settings.Select(x => x.KeepDeliveries).SingleAsync(cancel));
    }

    /// <summary>
    /// Whether somebody has to look after the backups. The last one counts, whoever has made it. Whether the nights are all right the files say and not the log: a program that is ended before it can
    /// say that something failed writes nothing down.
    /// </summary>
    public async Task<BackupWorry?> WorryAsync(Person actor, CancellationToken cancel = default)
    {
        Check(actor);
        if (Files() is not { } files)
        {
            return new BackupWorry(BackupWorryKind.Folder);
        }

        var last = await db.Log.AsNoTracking().Where(x => x.Action == LogAction.BackupMade || x.Action == LogAction.BackupFailed || x.Action == LogAction.BackupWithout || x.Action == LogAction.BackupShort).OrderByDescending(x => x.Id).FirstOrDefaultAsync(cancel);
        if (last is { Action: LogAction.BackupFailed })
        {
            return new BackupWorry(BackupWorryKind.Failed, last.CreateDate, TextCatalog.Get(actor.Language, "BackupTrouble." + last.Values[0]));
        }

        var night = files.FirstOrDefault(line => line.Occasion == BackupOccasion.Nightly)?.At;
        var since = night ?? settings.Local(await db.Accounts.MinAsync(x => x.CreateDate, cancel)); // on a new installation there was no night yet
        return since < settings.Now(clock) - Overdue ? new BackupWorry(BackupWorryKind.Old, night is { } at ? settings.Utc(at) : null)
            : last is { Action: LogAction.BackupWithout } ? new BackupWorry(BackupWorryKind.Without, last.CreateDate, last.Values[0])
            : last is { Action: LogAction.BackupShort } ? new BackupWorry(BackupWorryKind.Short, last.CreateDate, last.Values[0])
            : null;
    }

    /// <returns>Nothing when the folder cannot be read.</returns>
    private IReadOnlyList<BackupLine>? Files()
    {
        try
        {
            return store.List();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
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
    /// <param name="isSure">The person knows that deliveries go.</param>
    /// <returns>How many would go; then nothing was changed, and the person has to be asked. Nothing when it is done.</returns>
    /// <exception cref="RuleException">It is none of them.</exception>
    public async Task<int?> SaveKeepAsync(Person actor, int number, bool isSure, CancellationToken cancel = default)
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
            if (!isSure && await deliveries.CountAsync(number, cancel) is > 0 and var gone)
            {
                return gone;
            }

            setting.KeepDeliveries = number;
            log.Add(LogAction.KeepChanged, Severity.Info, actor, number.ToString(CultureInfo.InvariantCulture));
            await db.SaveChangesAsync(cancel);
        }

        await work.CommitAsync(CancellationToken.None);
        return null;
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
