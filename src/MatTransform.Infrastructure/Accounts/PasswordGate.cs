using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Accounts;

/// <summary>
/// Compares a typed password with the one of the account and counts wrong tries: five are free, then the next one waits. Comparing takes long, on purpose, so it comes before
/// anything is held; otherwise tries at the same moment would wait for each other, and everybody else for them.
/// </summary>
public sealed class PasswordGate(AppDbContext db, TimeProvider clock)
{
    private const int FreeTries = 5;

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

    /// <summary>A minute after the fifth wrong try, then two, four … up to an hour.</summary>
    internal static TimeSpan? WaitAfter(int failed) => failed < FreeTries ? null : TimeSpan.FromMinutes(Math.Min(60, Math.Pow(2, Math.Min(failed - FreeTries, 10))));

    private async Task<AccountTries?> HoldTriesAsync(long id, CancellationToken cancel)
    {
        await db.Database.ExecuteSqlAsync(
            $"""
            insert into "AccountTries" ("AccountId", "FailedSignIns", "FailedCodes", "TwoFactorStep")
            select "Id", 0, 0, 0 from "Account" where "Id" = {id}
            on conflict do nothing
            """, cancel);
        return await db.Tries.FromSql($"""select * from "AccountTries" where "AccountId" = {id} for update""").SingleOrDefaultAsync(cancel);
    }
}
