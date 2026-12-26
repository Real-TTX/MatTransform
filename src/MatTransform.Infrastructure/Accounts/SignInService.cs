using MatTransform.Core.Accounts;
using MatTransform.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Accounts;

/// <summary>Signs in with e-mail address and password.</summary>
public sealed class SignInService(AppDbContext db, PasswordGate gate, SessionService sessions)
{
    /// <returns>The token of the session, or nothing. Why it failed is not said: wrong address, wrong password, closed or locked for a moment.</returns>
    public async Task<string?> SignInAsync(string? email, string? password, bool persistent, ClientInfo client, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        if (await FindAsync(email, cancel) is not { } id || await gate.HoldAsync(id, cancel) is not { Disabled: false } account)
        {
            Passwords.Check(null, password);
            return null;
        }

        var token = gate.Try(account, password) == PasswordGate.Answer.Right ? await sessions.StartAsync(account, persistent, client) : null;

        // from here on nobody can call it off: a wrong try has to count
        await db.SaveChangesAsync(CancellationToken.None);
        await work.CommitAsync(CancellationToken.None);
        return token;
    }

    private async Task<long?> FindAsync(string? email, CancellationToken cancel)
    {
        if (!EmailAddress.TryRead(email, out var address))
        {
            return null;
        }

        var key = EmailAddress.Normalize(address);
        return await db.Accounts.Where(x => x.EmailKey == key).Select(x => (long?)x.Id).SingleOrDefaultAsync(cancel);
    }
}
