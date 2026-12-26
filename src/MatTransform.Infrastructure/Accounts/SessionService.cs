using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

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
        if (string.IsNullOrEmpty(token) || token.Length > 100)
        {
            return null;
        }

        var hash = Secrets.Hash(token);
        var now = Now;
        var row = await db.Sessions.AsNoTracking().Include(x => x.Account).SingleOrDefaultAsync(x => x.TokenHash == hash && x.ExpiresAt > now && !x.NeedsCode, cancel);
        if (row?.Account is not { Disabled: false } account)
        {
            return null;
        }

        current.Id = account.Id;
        if (now - row.LastSeenAt >= Glance)
        {
            var expires = now + (row.Persistent ? Long : Short);
            await db.Sessions.Where(x => x.Id == row.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.LastSeenAt, now).SetProperty(x => x.ExpiresAt, expires), cancel);
        }

        return new Session(row.Id, row.Persistent, new Person(account.Id, account.Name, account.Email, account.Language, account.Theme, account.Role));
    }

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

    /// <summary>Signs out everywhere but here.</summary>
    public Task EndOthersAsync(Session session, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        return db.Sessions.Where(x => x.AccountId == session.Person.Id && x.Id != session.Id).ExecuteDeleteAsync(cancel);
    }

    /// <summary>Opens a session for somebody whose password was right, and clears away what has ended. The caller saves.</summary>
    internal async Task<string> StartAsync(Account account, bool persistent, ClientInfo client)
    {
        var now = Now;
        await db.Sessions.Where(x => x.AccountId == account.Id && x.ExpiresAt < now).ExecuteDeleteAsync();
        var needsCode = account.TwoFactorAt is not null;
        var token = Secrets.NewToken();
        db.Sessions.Add(new AccountSession
        {
            Account = account,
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
}
