using MatTransform.Core.Accounts;
using MatTransform.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Accounts;

/// <summary>Signs in with e-mail address and password.</summary>
public sealed class SignInService(AppDbContext db, PasswordGate gate, SessionService sessions)
{
    private sealed record Found(long Id, string? Hash);

    /// <returns>The token of the session, or nothing. Why it failed is not said: wrong address, wrong password, closed or locked for a moment.</returns>
    public async Task<string?> SignInAsync(string? email, string? password, bool persistent, ClientInfo client, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        var found = await FindAsync(email, cancel);
        var typed = PasswordGate.Compare(found?.Hash, password);
        if (found is null)
        {
            return null;
        }

        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var (_, account) = await gate.CountAsync(found.Id, typed, cancel);
        var token = account is null ? null : await sessions.StartAsync(account, persistent, client);

        // from here on nobody can call it off: a wrong try has to count
        await db.SaveChangesAsync(CancellationToken.None);
        await work.CommitAsync(CancellationToken.None);
        return token;
    }

    /// <summary>The open account with this address. A closed one is like none.</summary>
    private async Task<Found?> FindAsync(string? email, CancellationToken cancel)
    {
        if (!EmailAddress.TryRead(email, out var address))
        {
            return null;
        }

        var key = EmailAddress.Normalize(address);
        return await db.Accounts.Where(x => x.EmailKey == key && !x.Disabled).Select(x => new Found(x.Id, x.PasswordHash)).SingleOrDefaultAsync(cancel);
    }
}
