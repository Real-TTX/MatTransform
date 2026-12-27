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
/// <param name="Supplier">Whose profile it is, when there is only one in it.</param>
/// <param name="Created">When it was made, in UTC.</param>
/// <param name="Seen">What the form carries along: only this is ever done.</param>
public sealed record RestoreView(string? Supplier, DateTime Created, IReadOnlyList<AreaCount> Areas, string Seen);

/// <summary>What was done.</summary>
public sealed record RestoreDone(int New, int Changed);

/// <summary>Restores a backup, step by step: look at it, choose, and then all of it at once or nothing.</summary>
public sealed class RestoreService(AppDbContext db, BackupStore store, BackupMaker maker, InstallationReader installation, RestoreWriter writer, LogWriter log, FixedSettings settings)
{
    /// <summary>Two people who restore at once do it one after the other. Whoever comes second finds that something has changed.</summary>
    private const int RestoreLock = 7131;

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
        return new RestoreView(file.Kind == BackupKind.Profile ? file.Profiles[0].Name : null, file.Created, [.. plan.Counts.Where(count => count.Area != RestoreArea.Settings || file.Settings is not null)], plan.Seen);
    }

    /// <summary>Makes a backup of what is here, and then does what the person has seen.</summary>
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
        await SaveBeforeAsync(actor, cancel);
        var done = await ChangeAsync(actor, file, areas, seen, cancel);
        if (source.Sent is { } sent)
        {
            store.DropSent(actor.Id, sent);
        }

        return done;
    }

    private async Task SaveBeforeAsync(Person actor, CancellationToken cancel)
    {
        try
        {
            await maker.MakeAsync(BackupOccasion.Before, actor, cancel);
        }
        catch (BackupException ex)
        {
            throw new RuleException("Rule.RestoreBackup", null, TextCatalog.Get(actor.Language, "BackupTrouble." + ex.Trouble));
        }
    }

    private async Task<RestoreDone> ChangeAsync(Person actor, BackupContent file, IReadOnlySet<RestoreArea> areas, string seen, CancellationToken cancel)
    {
        try
        {
            await using var work = await db.Database.BeginTransactionAsync(cancel);
            await HoldAsync(cancel);
            await StillAllowed.DemandAsync(db, actor, Right.Manage, cancel);
            var (here, begun) = (await installation.NowAsync(cancel), await installation.BegunAsync(cancel));
            if (RestorePlan.Of(file, here, RestorePlan.AllAreas, begun).Seen != seen)
            {
                throw new ConflictException();
            }

            var plan = RestorePlan.Of(file, here, areas, begun);
            var done = new RestoreDone(plan.Counts.Sum(count => count.New), plan.Counts.Sum(count => count.Changed));
            if (done is { New: 0, Changed: 0 })
            {
                return done;
            }

            await writer.WriteAsync(actor, plan, cancel);
            log.Add(LogAction.BackupRestored, Severity.Info, actor, DateOnly.FromDateTime(settings.Local(file.Created)).ToString("O", CultureInfo.InvariantCulture), Text(done.New), Text(done.Changed));
            await db.SaveChangesAsync(cancel);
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
        }

        static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Holds everything there is until the end, in the order in which everybody does: the profiles, then the targets. The lists themselves are not held: whoever calculates one looks again.</summary>
    private async Task HoldAsync(CancellationToken cancel)
    {
        await db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock({RestoreLock})", cancel);
        await db.Database.ExecuteSqlAsync($"""select 1 from "SupplierProfile" order by "Id" for update""", cancel);
        await db.Database.ExecuteSqlAsync($"""select 1 from "Target" order by "Id" for update""", cancel);
        await db.Database.ExecuteSqlAsync($"""select 1 from "SavedRule" order by "Id" for update""", cancel);
        await db.Database.ExecuteSqlAsync($"""select 1 from "Setting" for update""", cancel);
    }

    private BackupContent Read(Person actor, RestoreSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        using var file = source.Sent is { } sent ? store.OpenSent(actor.Id, sent) : store.Open(source.Name ?? "");
        return BackupReader.Read(file);
    }

    private static void Check(Person actor)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.Manage);
    }
}
