using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MatTransform.Infrastructure.Accounts;

/// <summary>The own account: registering the first person, name, address, look and password.</summary>
public sealed class AccountService(AppDbContext db, PasswordGate gate, SessionService sessions)
{
    /// <summary>The address of the administrator made at the start when none is given.</summary>
    public const string SeededAddress = "admin@mattransform.local";

    private const int FirstAccountLock = 7130;

    /// <summary>Whether nobody is there yet: then the first person registers and becomes the administrator.</summary>
    public async Task<bool> IsFreshAsync(CancellationToken cancel = default) => !await db.Accounts.AnyAsync(cancel);

    /// <summary>Makes the first account, an administrator, and signs it in. Afterwards registering is closed.</summary>
    /// <returns>The token of the session.</returns>
    /// <exception cref="ForbiddenException">Somebody is there already.</exception>
    public async Task<string> RegisterFirstAsync(string? name, string? email, string? password, string language, ClientInfo client, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        var account = NewAdministrator(name, email, password, language);
        return await AddFirstAsync(account, () => sessions.StartAsync(account, false, client), cancel) ?? throw new ForbiddenException();
    }

    /// <summary>Makes the administrator at the start of the program, so that no stranger can be the first to register. Does nothing once somebody is there.</summary>
    /// <returns>Whether it was made.</returns>
    public async Task<bool> SeedAsync(string? email, string? password, CancellationToken cancel = default)
    {
        if (string.IsNullOrWhiteSpace(password) || !await IsFreshAsync(cancel))
        {
            return false;
        }

        var account = NewAdministrator("Administrator", string.IsNullOrWhiteSpace(email) ? SeededAddress : email, password, Languages.German);
        return await AddFirstAsync(account, () => Task.FromResult(true), cancel);
    }

    /// <summary>Changes name and language.</summary>
    public Task SaveProfileAsync(Person person, string? name, string? language, CancellationToken cancel = default)
    {
        var read = ReadName(name);
        return ChangeAsync(person, account => (account.Name, account.Language) = (read, Languages.Read(language)), cancel);
    }

    /// <summary>Changes the address of the sign-in.</summary>
    public async Task ChangeEmailAsync(Person person, string? email, string? password, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(person);
        var address = EmailAddress.Read(email);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var account = await gate.DemandAsync(work, person.Id, password, "Password", cancel);
        (account.Email, account.EmailKey) = (address, EmailAddress.Normalize(address));
        try
        {
            await db.SaveAsync(cancel);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new RuleException("Rule.EmailTaken", "Email");
        }

        await work.CommitAsync(CancellationToken.None);
    }

    /// <summary>Changes the password and signs out everywhere else.</summary>
    public async Task ChangePasswordAsync(Session session, string? old, string? password, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var account = await gate.DemandAsync(work, session.Person.Id, old, "Old", cancel);
        Passwords.Demand(password, account.Email);
        account.PasswordHash = Passwords.Hash(password!);
        await db.SaveAsync(cancel);
        await sessions.EndOthersAsync(session, cancel);
        await work.CommitAsync(CancellationToken.None);
    }

    public Task SaveLanguageAsync(Person person, string? language, CancellationToken cancel = default) => ChangeAsync(person, account => account.Language = Languages.Read(language), cancel);

    /// <summary>Remembers light or dark; anything else follows the system.</summary>
    public Task SaveThemeAsync(Person person, string? theme, CancellationToken cancel = default) => ChangeAsync(person, account => account.Theme = Themes.Read(theme), cancel);

    /// <summary>Adds the account when nobody is there yet; two people at the same moment wait for each other, so only one is the first.</summary>
    private async Task<T?> AddFirstAsync<T>(Account account, Func<Task<T>> then, CancellationToken cancel)
    {
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        await db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock({FirstAccountLock})", cancel);
        if (!await IsFreshAsync(cancel))
        {
            return default;
        }

        db.Accounts.Add(account);
        var made = await then();
        await db.SaveChangesAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
        return made;
    }

    /// <summary>Changes the own account while its row is held: two quick clicks follow each other instead of standing in each other's way.</summary>
    private async Task ChangeAsync(Person person, Action<Account> change, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(person);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        change(await gate.HoldAsync(person.Id, cancel) ?? throw new NotFoundException());
        await db.SaveAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
    }

    private static Account NewAdministrator(string? name, string? email, string? password, string language)
    {
        var address = EmailAddress.Read(email);
        var account = new Account
        {
            Name = ReadName(name),
            Email = address,
            EmailKey = EmailAddress.Normalize(address),
            Language = Languages.Read(language),
            Role = AppRole.Administrator,
        };
        Passwords.Demand(password, address);
        account.PasswordHash = Passwords.Hash(password!);
        return account;
    }

    private static string ReadName(string? name)
    {
        name = name?.Trim();
        return string.IsNullOrEmpty(name) || name.Any(char.IsControl) ? throw new RuleException("Rule.Name", "Name")
            : name.Length > Limits.PersonName ? throw new RuleException("Rule.TooLong", "Name", Limits.PersonName) : name;
    }
}
