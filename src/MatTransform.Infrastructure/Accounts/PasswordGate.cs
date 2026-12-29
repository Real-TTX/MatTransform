using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Log;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Log;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MatTransform.Infrastructure.Accounts;

/// <summary>
/// Compares a typed password with the one of the account and counts wrong tries: five are free, then the next one waits. Comparing takes long, on purpose, so it comes before
/// anything is held; otherwise tries at the same moment would wait for each other, and everybody else for them.
/// </summary>
public sealed class PasswordGate(AppDbContext db, LogWriter log, TimeProvider clock)
{
    private const int FreeTries = 5;

    /// <summary>So long after typing the password nobody is asked for it again.</summary>
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(15);

    internal enum Answer
    {
        Right,
        Wrong,

        /// <summary>Too many tries, or no such account. The try does not count.</summary>
        Wait,
    }

    /// <summary>A typed password, compared with the hash the account had at this moment.</summary>
    internal sealed record Typed(string? Hash, bool Fits);

    /// <summary>Compares, also without a hash and while the account waits: the time must not tell.</summary>
    internal static Typed Compare(string? hash, string? password) => new(hash, Passwords.Check(hash, password));

    /// <summary>The account, its row held until the transaction ends.</summary>
    internal Task<Account?> HoldAsync(long id, CancellationToken cancel) =>
        db.Accounts.FromSql($"""select *, xmin from "Account" where "Id" = {id} for update""").SingleOrDefaultAsync(cancel);

    /// <summary>Counts a try; of many at the same moment one after the other. The caller has begun a transaction and saves, also after a wrong try.</summary>
    /// <returns>The answer, and the held account when the password is right.</returns>
    internal async Task<(Answer Answer, Account? Account)> CountAsync(long id, Typed typed, CancellationToken cancel)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var tries = await HoldTriesAsync(id, cancel);
        if (tries is null || tries.LockedUntil > now)
        {
            return (Answer.Wait, null);
        }

        var account = await HoldAsync(id, cancel);
        if (account is not null && typed.Fits && typed.Hash == account.PasswordHash) // another hash: the password was changed in the meantime
        {
            (tries.FailedSignIns, tries.LockedUntil) = (0, null); // wrong codes have a count of their own
            return (Answer.Right, account);
        }

        tries.FailedSignIns++;
        tries.LockedUntil = WaitAfter(tries.FailedSignIns) is { } wait ? now + wait : null;
        if (tries.LockedUntil is not null && account is not null)
        {
            log.Add(LogAction.PasswordLocked, Severity.Warning, null, account.Email);
        }

        return (Answer.Wrong, null);
    }

    /// <summary>Changes the account of somebody who is signed in and has typed the password once more.</summary>
    /// <exception cref="RuleException">The password is wrong, or there were too many tries.</exception>
    internal async Task ChangeAsync(long id, string? password, string field, Func<Account, Task> change, CancellationToken cancel)
    {
        var typed = Compare(await db.Accounts.Where(x => x.Id == id).Select(x => x.PasswordHash).SingleOrDefaultAsync(cancel), password);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var (answer, account) = await CountAsync(id, typed, cancel);
        if (account is null)
        {
            await db.SaveChangesAsync(CancellationToken.None);
            await work.CommitAsync(CancellationToken.None);
            throw new RuleException(answer == Answer.Wait ? "Rule.Wait" : "Rule.PasswordWrong", field);
        }

        await change(account);
        await db.SaveAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
    }

    /// <summary>Whether the password was typed a short while ago. Otherwise a page with weighty changes asks for it.</summary>
    internal async Task<bool> IsFreshAsync(Session session, CancellationToken cancel)
    {
        var from = clock.GetUtcNow().UtcDateTime - Fresh;
        return await db.Sessions.AnyAsync(x => x.Id == session.Id && x.PasswordAt >= from, cancel);
    }

    /// <summary>The same for weighty changes in the own session: whoever has typed the password a short while ago need not do it again.</summary>
    internal async Task ChangeAsync(Session session, string? password, string field, Func<Account, Task> change, CancellationToken cancel)
    {
        if (!await IsFreshAsync(session, cancel))
        {
            var now = clock.GetUtcNow().UtcDateTime;
            await ChangeAsync(session.Person.Id, password, field, async account =>
            {
                await db.Sessions.Where(x => x.Id == session.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.PasswordAt, now), cancel);
                await change(account);
            }, cancel);
            return;
        }

        await using var work = await db.Database.BeginTransactionAsync(cancel);
        await HoldTriesAsync(session.Person.Id, cancel); // before the account, in the same order as everywhere
        await change(await HoldAsync(session.Person.Id, cancel) ?? throw new NotFoundException());
        await db.SaveAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
    }

    /// <summary>A minute after the fifth wrong try, then two, four … up to an hour.</summary>
    internal static TimeSpan? WaitAfter(int failed) => failed < FreeTries ? null : TimeSpan.FromMinutes(Math.Min(60, Math.Pow(2, Math.Min(failed - FreeTries, 10))));

    /// <summary>The wrong tries at the account, held until the transaction ends. Whoever also needs the account holds that afterwards.</summary>
    /// <returns>Nothing when there is no such account any more.</returns>
    internal async Task<AccountTries?> HoldTriesAsync(long id, CancellationToken cancel) => await FindTriesAsync(id, cancel) ?? await AddTriesAsync(id, cancel);

    private Task<AccountTries?> FindTriesAsync(long id, CancellationToken cancel) =>
        db.Tries.FromSql($"""select * from "AccountTries" where "AccountId" = {id} for update""").SingleOrDefaultAsync(cancel);

    private async Task<AccountTries?> AddTriesAsync(long id, CancellationToken cancel)
    {
        const string before = "tries";
        var work = db.Database.CurrentTransaction!;
        await work.CreateSavepointAsync(before, cancel);
        try
        {
            await db.Database.ExecuteSqlAsync(
                $"""
                insert into "AccountTries" ("AccountId", "FailedSignIns", "FailedCodes", "TwoFactorStep")
                select "Id", 0, 0, 0 from "Account" where "Id" = {id}
                on conflict do nothing
                """, cancel);
        }
        catch (PostgresException ex) when (AppDbContext.IsGone(ex)) // an administrator has removed the account at this very moment
        {
            await work.RollbackToSavepointAsync(before, cancel);
            return null;
        }

        return await FindTriesAsync(id, cancel);
    }
}
