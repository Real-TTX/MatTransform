using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MatTransform.Infrastructure.Accounts;

/// <summary>A device somebody is signed in with.</summary>
public sealed record SessionLine(long Id, DateTime LastSeenAt, string? IpAddress, string? UserAgent, bool Current);

/// <summary>
/// Open sessions. The cookie holds a random token, the table its hash: whoever reads the table cannot sign in with it. The person is read anew for each request, so a new
/// role, a closed account or a new password counts at once.
/// </summary>
public sealed class SessionService(AppDbContext db, CurrentAccount current, TimeProvider clock)
{
    private static readonly TimeSpan Half = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan Short = TimeSpan.FromHours(12);
    private static readonly TimeSpan Long = TimeSpan.FromDays(30);
    private static readonly TimeSpan Glance = TimeSpan.FromMinutes(5);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>The session behind a cookie. Nothing when it has ended, and as long as a code is missing.</summary>
    public async Task<Session?> FindAsync(string? token, CancellationToken cancel = default)
    {
        if (await RowAsync(token, needsCode: false, cancel) is not { Account: { } account } row)
        {
            return null;
        }

        current.Id = account.Id;
        var now = Now;
        if (now - row.LastSeenAt >= Glance)
        {
            var expires = now + (row.Persistent ? Long : Short);
            await db.Sessions.Where(x => x.Id == row.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.LastSeenAt, now).SetProperty(x => x.ExpiresAt, expires), cancel);
            try
            {
                await SeenAsync(account.Id, now, cancel);
            }
            catch (PostgresException ex) when (AppDbContext.IsGone(ex))
            {
                return null; // an administrator has removed the account at this very moment
            }
        }

        return new Session(row.Id, row.Persistent, new Person(account.Id, account.Name, account.Email, account.Language, account.Theme, account.Role));
    }

    /// <summary>The session behind a cookie whose code is still missing.</summary>
    public async Task<HalfSession?> FindHalfAsync(string? token, CancellationToken cancel = default) =>
        await RowAsync(token, needsCode: true, cancel) is { Account: { } account } row ? new HalfSession(row.Id, row.Persistent, account.Id, account.Language) : null;

    public async Task<IReadOnlyList<SessionLine>> ListAsync(Session session, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        var now = Now;
        return await db.Sessions.Where(x => x.AccountId == session.Person.Id && x.ExpiresAt > now && !x.NeedsCode).OrderByDescending(x => x.Id == session.Id).ThenByDescending(x => x.LastSeenAt)
            .Select(x => new SessionLine(x.Id, x.LastSeenAt, x.IpAddress, x.UserAgent, x.Id == session.Id)).ToListAsync(cancel);
    }

    /// <summary>Signs out one device of the person.</summary>
    public Task EndAsync(Person person, long session, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(person);
        return db.Sessions.Where(x => x.Id == session && x.AccountId == person.Id).ExecuteDeleteAsync(cancel);
    }

    /// <summary>Gives up a sign-in whose code is missing.</summary>
    public Task EndAsync(HalfSession half, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(half);
        return db.Sessions.Where(x => x.Id == half.Id && x.NeedsCode).ExecuteDeleteAsync(cancel);
    }

    /// <summary>Signs out everywhere but here.</summary>
    public Task EndOthersAsync(Session session, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        return db.Sessions.Where(x => x.AccountId == session.Person.Id && x.Id != session.Id).ExecuteDeleteAsync(cancel);
    }

    /// <summary>Signs out everywhere.</summary>
    internal Task EndAllAsync(long account, CancellationToken cancel) => db.Sessions.Where(x => x.AccountId == account).ExecuteDeleteAsync(cancel);

    /// <summary>The code was right. The session gets a new token, so that a cookie from before is worth nothing.</summary>
    /// <returns>The new token; nothing when the session has ended in the meantime.</returns>
    internal async Task<string?> CompleteAsync(HalfSession half)
    {
        var now = Now;
        var (token, expires) = (Secrets.NewToken(), now + (half.Persistent ? Long : Short));
        var hash = Secrets.Hash(token);
        var changed = await db.Sessions.Where(x => x.Id == half.Id && x.NeedsCode && x.ExpiresAt > now).ExecuteUpdateAsync(set => set
            .SetProperty(x => x.TokenHash, hash).SetProperty(x => x.NeedsCode, false).SetProperty(x => x.LastSeenAt, now).SetProperty(x => x.ExpiresAt, expires));
        if (changed == 0)
        {
            return null;
        }

        await SeenAsync(half.AccountId, now, CancellationToken.None);
        return token;
    }

    /// <summary>Opens a session for somebody whose password was right, and clears away what has ended. The account is stored already. The caller saves.</summary>
    internal async Task<string> StartAsync(Account account, bool persistent, ClientInfo client)
    {
        var now = Now;
        await db.Sessions.Where(x => x.AccountId == account.Id && x.ExpiresAt < now).ExecuteDeleteAsync();
        var needsCode = account.TwoFactorAt is not null;
        if (!needsCode)
        {
            await SeenAsync(account.Id, now, CancellationToken.None);
        }

        var token = Secrets.NewToken();
        db.Sessions.Add(new AccountSession
        {
            AccountId = account.Id,
            TokenHash = Secrets.Hash(token),
            CreateDate = now,
            PasswordAt = now,
            LastSeenAt = now,
            ExpiresAt = now + (needsCode ? Half : persistent ? Long : Short),
            Persistent = persistent,
            NeedsCode = needsCode,
            IpAddress = client.IpAddress,
            UserAgent = client.UserAgent is { Length: > Limits.UserAgent } agent ? agent[..Limits.UserAgent] : client.UserAgent,
        });
        return token;
    }

    private async Task<AccountSession?> RowAsync(string? token, bool needsCode, CancellationToken cancel)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 100)
        {
            return null;
        }

        var (hash, now) = (Secrets.Hash(token), Now);
        var row = await db.Sessions.AsNoTracking().Include(x => x.Account).SingleOrDefaultAsync(x => x.TokenHash == hash && x.ExpiresAt > now && x.NeedsCode == needsCode, cancel);
        return row?.Account is { Disabled: false } ? row : null;
    }

    private Task<int> SeenAsync(long account, DateTime now, CancellationToken cancel) => db.Database.ExecuteSqlAsync(
        $"""
        insert into "AccountTries" ("AccountId", "FailedSignIns", "FailedCodes", "TwoFactorStep", "LastSeenAt") values ({account}, 0, 0, 0, {now})
        on conflict ("AccountId") do update set "LastSeenAt" = excluded."LastSeenAt"
        """, cancel);
}
