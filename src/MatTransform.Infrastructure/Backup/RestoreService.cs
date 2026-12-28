using System.Data;
using System.Globalization;
using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Backup;
using MatTransform.Core.Log;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Log;
using MatTransform.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MatTransform.Infrastructure.Backup;

/// <summary>Where a backup comes from that somebody wants to restore.</summary>
/// <param name="Name">One from the list.</param>
/// <param name="Sent">One that this person has sent, see <see cref="RestoreService.ReceiveAsync"/>.</param>
public sealed record RestoreSource(string? Name, string? Sent);

/// <summary>What the backup would change.</summary>
/// <param name="Supplier">Whose profile it is, when the file is one profile and no backup of everything.</param>
/// <param name="Profile">That profile as it is here already.</param>
/// <param name="Created">When it was made, in UTC.</param>
/// <param name="Seen">What the form carries along: only this is ever done.</param>
/// <param name="Keep">How many deliveries stay here and in the backup; nothing when it does not say it.</param>
/// <param name="Rivals">Suppliers here whose lists are not recognised any more after that, see <see cref="RestorePlan.Rivals"/>.</param>
public sealed record RestoreView(string? Supplier, long? Profile, DateTime Created, IReadOnlyList<AreaCount> Areas, string Seen, KeepCompared? Keep, IReadOnlyList<string> Rivals);

/// <summary>What was done.</summary>
/// <param name="Profile">The one from the file, when the file is one profile.</param>
public sealed record RestoreDone(int New, int Changed, long? Profile = null);

/// <summary>Restores a backup, step by step: look at it, choose, and then all of it at once or nothing.</summary>
public sealed class RestoreService(AppDbContext db, BackupStore store, BackupMaker maker, InstallationReader installation, RestoreWriter writer, LogWriter log, FixedSettings settings, TimeProvider clock)
{

    /// <summary>Takes in a file from somebody's computer. Nothing is changed by that.</summary>
    /// <returns>By this the same person finds it again within the next hour.</returns>
    /// <exception cref="RuleException">It is too large.</exception>
    public Task<string> ReceiveAsync(Person actor, Stream file, CancellationToken cancel = default)
    {
        Check(actor);
        return store.ReceiveAsync(actor.Id, file, cancel);
    }

    /// <summary>Compares the backup with what is here.</summary>
    /// <exception cref="RuleException">It is no backup, or it does not fit to what is here.</exception>
    /// <exception cref="NotFoundException">There is no such backup.</exception>
    public async Task<RestoreView> LookAsync(Person actor, RestoreSource source, CancellationToken cancel = default)
    {
        Check(actor);
        var file = Read(actor, source);
        await using var moment = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancel);
        var plan = RestorePlan.Of(file, await installation.NowAsync(cancel), RestorePlan.AllAreas, await installation.BegunAsync(cancel));
        var isProfile = file.Kind == BackupKind.Profile;
        return new RestoreView(isProfile ? file.Profiles[0].Name : null, await ProfileAsync(file, cancel), file.Created, [.. plan.Counts.Where(count => count.IsInFile || (!isProfile && count.OnlyHere > 0))], plan.Seen, plan.Keep, plan.Rivals);
    }

    /// <summary>Makes a backup of what is here, and then does what the person has seen. When nothing comes of it that backup goes again.</summary>
    /// <param name="areas">What to take. The rest stays as it is.</param>
    /// <param name="seen">From <see cref="LookAsync"/>.</param>
    /// <exception cref="ConflictException">Something has changed since then. Nothing was done.</exception>
    /// <exception cref="RuleException">It cannot be done. Nothing was done.</exception>
    public async Task<RestoreDone> RestoreAsync(Person actor, RestoreSource source, IReadOnlySet<RestoreArea> areas, string seen, CancellationToken cancel = default)
    {
        Check(actor);
        ArgumentNullException.ThrowIfNull(areas);
        if (areas.Count == 0)
        {
            throw new RuleException("Rule.RestoreNothing", "Areas");
        }

        var file = Read(actor, source);
        var hasNews = false;
        await using (await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancel))
        {
            hasNews = (await PlanAsync(file, areas, seen, cancel)).Counts.Any(count => count.HasNews); // what cannot be done is said before anything is made
        }

        var done = hasNews ? await ChangeAsync(actor, file, areas, seen, await SaveBeforeAsync(actor, cancel), cancel) : new RestoreDone(0, 0, await ProfileAsync(file, cancel));
        if (source.Sent is { } sent)
        {
            store.DropSent(actor.Id, sent);
        }

        return done;
    }

    /// <exception cref="ConflictException">It is not what the person has seen.</exception>
    private async Task<RestorePlan> PlanAsync(BackupContent file, IReadOnlySet<RestoreArea> areas, string seen, CancellationToken cancel)
    {
        var (here, begun) = (await installation.NowAsync(cancel), await installation.BegunAsync(cancel));
        return RestorePlan.Of(file, here, RestorePlan.AllAreas, begun).Seen == seen ? RestorePlan.Of(file, here, areas, begun) : throw new ConflictException();
    }

    /// <returns>What it is called.</returns>
    private async Task<string> SaveBeforeAsync(Person actor, CancellationToken cancel)
    {
        try
        {
            return await maker.MakeAsync(BackupOccasion.Before, actor, cancel);
        }
        catch (BackupException ex)
        {
            throw new RuleException("Rule.RestoreBackup", null, TextCatalog.Get(actor.Language, "BackupTrouble." + ex.Trouble));
        }
    }

    /// <param name="before">The backup of what is here. It only stays when something may have changed since.</param>
    private async Task<RestoreDone> ChangeAsync(Person actor, BackupContent file, IReadOnlySet<RestoreArea> areas, string seen, string before, CancellationToken cancel)
    {
        var mayBeDone = false;
        try
        {
            await using var work = await db.Database.BeginTransactionAsync(cancel);
            await HoldAsync(cancel);
            await StillAllowed.DemandAsync(db, actor, Right.Manage, cancel);
            var plan = await PlanAsync(file, areas, seen, cancel);
            var done = new RestoreDone(plan.Counts.Sum(count => count.New), plan.Counts.Sum(count => count.Changed));
            await writer.WriteAsync(actor, plan, cancel);
            log.Add(LogAction.BackupRestored, Severity.Info, actor, DateOnly.FromDateTime(settings.Local(file.Created)).ToString("O", CultureInfo.InvariantCulture), Text(done.New), Text(done.Changed));
            await db.SaveChangesAsync(cancel);
            done = done with { Profile = await ProfileAsync(file, cancel) };
            mayBeDone = true; // when the connection breaks off now, nobody knows
            await work.CommitAsync(CancellationToken.None);
            return done;
        }
        catch (DbUpdateException ex) when (AppDbContext.IsDuplicate(ex.InnerException)) // somebody has made something new with the same name at this moment
        {
            throw new ConflictException(ex);
        }
        catch (Exception ex) when ((ex as PostgresException ?? ex.InnerException as PostgresException) is { SqlState: PostgresErrorCodes.DeadlockDetected })
        {
            throw new ConflictException(ex);
        }
        finally
        {
            db.ChangeTracker.Clear();
            if (!mayBeDone)
            {
                store.Delete(before);
            }
        }

        static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Holds everything there is until the end, in the order in which everybody does: the profiles, then the targets. The lists themselves are not held: whoever calculates one looks again. The
    /// settings are always there, so of two people who restore at once the second one waits here, also when there is nothing else yet, and finds that something has changed.
    /// </summary>
    private async Task HoldAsync(CancellationToken cancel)
    {
        await db.Database.ExecuteSqlAsync($"""select 1 from "SupplierProfile" order by "Id" for update""", cancel);
        await db.Database.ExecuteSqlAsync($"""select 1 from "Target" order by "Id" for update""", cancel);
        await db.Database.ExecuteSqlAsync($"""select 1 from "SavedRule" order by "Id" for update""", cancel);
        await db.Database.ExecuteSqlAsync($"""select 1 from "Setting" for update""", cancel);
    }

    private async Task<long?> ProfileAsync(BackupContent file, CancellationToken cancel) =>
        file.Kind != BackupKind.Profile ? null : await db.Profiles.Where(x => x.Key == file.Profiles[0].Key).Select(x => (long?)x.Id).FirstOrDefaultAsync(cancel);

    private BackupContent Read(Person actor, RestoreSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        using var file = source.Sent is { } sent ? store.OpenSent(actor.Id, sent) : store.Open(source.Name ?? "");
        return BackupReader.Read(file, clock.GetUtcNow().UtcDateTime);
    }

    private static void Check(Person actor)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.Manage);
    }
}
