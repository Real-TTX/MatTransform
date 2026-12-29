using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Log;
using MatTransform.Core.Mail;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Log;
using MatTransform.Infrastructure.Mail;
using MatTransform.Infrastructure.Targets;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Accounts;

/// <summary>The own account: registering the first person, name, address, look and password.</summary>
public sealed class AccountService(AppDbContext db, PasswordGate gate, SessionService sessions, ResetService resets, MailQueue mails, SampleMaker sample, LogWriter log)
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
        return await AddFirstAsync(account, false, () => sessions.StartAsync(account, false, client), cancel) ?? throw new ForbiddenException();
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
        return await AddFirstAsync(account, true, () => Task.FromResult(true), cancel);
    }

    /// <summary>Changes name and language.</summary>
    public Task SaveProfileAsync(Person person, string? name, string? language, CancellationToken cancel = default)
    {
        var read = PersonName.Read(name);
        return ChangeAsync(person, account =>
        {
            if (account.Name != read)
            {
                log.Add(LogAction.PersonChanged, Severity.Info, person, account.Name, read);
            }

            (account.Name, account.Language) = (read, Languages.Read(language));
        }, cancel);
    }

    /// <summary>Changes the address of the sign-in. The old one is told: whoever reads it may not be the one who has done this.</summary>
    public async Task ChangeEmailAsync(Person person, string? email, string? password, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(person);
        var address = EmailAddress.Read(email);
        await gate.ChangeAsync(person.Id, password, "Password", async account =>
        {
            if (account.Email == address)
            {
                return;
            }

            await mails.AddNoteAsync(MailKind.EmailChanged, new Recipient(account.Email, account.Name, account.Language), cancel, address);
            log.Add(LogAction.EmailChanged, Severity.Info, person, account.Email, address);
            (account.Email, account.EmailKey) = (address, EmailAddress.Normalize(address));
            await resets.EndLinksAsync(account.Id, cancel);
            await db.SaveEmailAsync(cancel);
        }, cancel);
    }

    /// <summary>Changes the password and signs out everywhere else.</summary>
    public Task ChangePasswordAsync(Session session, string? old, string? password, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        return gate.ChangeAsync(session.Person.Id, old, "Old", async account =>
        {
            Passwords.Demand(password, account.Email);
            if (password == old)
            {
                throw new RuleException("Rule.PasswordSame", "Password"); // whoever changes it out of worry must not believe that it is a new one
            }

            account.PasswordHash = Passwords.Hash(password!);
            await sessions.EndOthersAsync(session, cancel);
            await resets.EndLinksAsync(account.Id, cancel);
            await mails.AddNoteAsync(MailKind.PasswordChanged, new Recipient(account.Email, account.Name, account.Language), cancel);
            log.Add(LogAction.PasswordChanged, Severity.Info, session.Person);
        }, cancel);
    }

    public Task SaveLanguageAsync(Person person, string? language, CancellationToken cancel = default) => ChangeAsync(person, account => account.Language = Languages.Read(language), cancel);

    /// <summary>Remembers light or dark; anything else follows the system.</summary>
    public Task SaveThemeAsync(Person person, string? theme, CancellationToken cancel = default) => ChangeAsync(person, account => account.Theme = Themes.Read(theme), cancel);

    /// <summary>Adds the account when nobody is there yet; two people at the same moment wait for each other, so only one is the first.</summary>
    /// <param name="atStart">The program makes it by itself, nobody has registered.</param>
    private async Task<T?> AddFirstAsync<T>(Account account, bool atStart, Func<Task<T>> then, CancellationToken cancel)
    {
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        await db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock({FirstAccountLock})", cancel);
        if (!await IsFreshAsync(cancel))
        {
            return default;
        }

        db.Accounts.Add(account);
        await db.SaveChangesAsync(cancel);
        if (atStart)
        {
            log.Add(LogAction.FirstAccount, Severity.Info, null, account.Name);
        }
        else
        {
            log.AddOwn(LogAction.FirstAccount, Severity.Info, account, account.Name);
        }

        await sample.MakeAsync(account.Language, cancel);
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
            Name = PersonName.Read(name),
            Email = address,
            EmailKey = EmailAddress.Normalize(address),
            Language = Languages.Read(language),
            Role = AppRole.Administrator,
        };
        Passwords.Demand(password, address);
        account.PasswordHash = Passwords.Hash(password!);
        return account;
    }
}
