using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace MatTransform.Infrastructure.Accounts;

/// <summary>Compares a typed password with the one of the account and counts wrong tries: five are free, then the next one waits.</summary>
public sealed class PasswordGate(AppDbContext db, TimeProvider clock)
{
    private const int FreeTries = 5;

    internal enum Answer
    {
        Right,
        Wrong,

        /// <summary>Too many tries. The password was not looked at, and the try does not count.</summary>
        Wait,
    }

    /// <summary>The account, its row held until the transaction ends: of many tries at the same moment one after the other is counted.</summary>
    internal Task<Account?> HoldAsync(long id, CancellationToken cancel) =>
        db.Accounts.FromSql($"""select *, xmin from "Account" where "Id" = {id} for update""").SingleOrDefaultAsync(cancel);

    /// <summary>The answer to a password for an account that is held. The caller saves, also after a wrong one.</summary>
    internal Answer Try(Account account, string? password)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var right = Passwords.Check(account.PasswordHash, password); // also while it is locked: the time must not tell
        if (account.LockedUntil > now)
        {
            return Answer.Wait;
        }

        if (right)
        {
            (account.FailedSignIns, account.LockedUntil) = (0, null); // wrong codes have a count of their own
            return Answer.Right;
        }

        account.FailedSignIns++;
        account.LockedUntil = WaitAfter(account.FailedSignIns) is { } wait ? now + wait : null;
        return Answer.Wrong;
    }

    /// <summary>The held account of somebody who is signed in and types the password once more.</summary>
    /// <exception cref="RuleException">The password is wrong, or there were too many tries.</exception>
    internal async Task<Account> DemandAsync(IDbContextTransaction work, long id, string? password, string field, CancellationToken cancel)
    {
        var account = await HoldAsync(id, cancel) ?? throw new NotFoundException();
        var answer = Try(account, password);
        if (answer == Answer.Right)
        {
            return account;
        }

        await db.SaveChangesAsync(CancellationToken.None);
        await work.CommitAsync(CancellationToken.None);
        throw new RuleException(answer == Answer.Wait ? "Rule.Wait" : "Rule.PasswordWrong", field);
    }

    /// <summary>A minute after the fifth wrong try, then two, four … up to an hour.</summary>
    internal static TimeSpan? WaitAfter(int failed) => failed < FreeTries ? null : TimeSpan.FromMinutes(Math.Min(60, Math.Pow(2, Math.Min(failed - FreeTries, 10))));
}
