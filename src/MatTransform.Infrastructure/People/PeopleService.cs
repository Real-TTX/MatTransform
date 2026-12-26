using System.Text.RegularExpressions;
using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Common;
using MatTransform.Core.Log;
using MatTransform.Core.Mail;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Log;
using MatTransform.Infrastructure.Mail;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.People;

public sealed record PersonLine(long Id, string Name, string Email, AppRole Role, bool Disabled, DateTime? LastSeenAt);

/// <summary>A person for the page.</summary>
/// <param name="Own">It is the one who looks at it. Nobody changes the own rights.</param>
public sealed record PersonView(long Id, string Name, string Email, AppRole Role, bool Disabled, bool TwoFactor, DateTime? LastSeenAt, uint Version, bool Own);

/// <summary>The form of a person.</summary>
public sealed record PersonInput(string? Name, string? Email, AppRole? Role, bool Disabled, uint Version);

/// <summary>The accounts of the others. Everybody changes the own one under "Mein Konto", and the rights there never.</summary>
public sealed class PeopleService(
    AppDbContext db, PasswordGate gate, SessionService sessions, TwoFactorService twoFactor, ResetService resets, MailQueue mails, LogWriter log)
{
    /// <summary>How many there are at all.</summary>
    public Task<int> CountAsync(Person actor, CancellationToken cancel = default)
    {
        Check(actor);
        return db.Accounts.CountAsync(cancel);
    }

    /// <param name="search">Part of a name or an address.</param>
    public async Task<PageOf<PersonLine>> ListAsync(Person actor, string? search, int page, CancellationToken cancel = default)
    {
        Check(actor);
        var people = db.Accounts.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var word = $"%{Regex.Replace(search.Trim(), @"[\\%_]", @"\$0")}%"; // these signs mean themselves
            people = people.Where(x => EF.Functions.ILike(x.Name, word, @"\") || EF.Functions.ILike(x.Email, word, @"\"));
        }

        var total = await people.CountAsync(cancel);
        page = PageOf<PersonLine>.Nearest(page, Limits.PeopleAPage, total);
        var rows = await people.OrderBy(x => x.Name).ThenBy(x => x.Id).Skip((page - 1) * Limits.PeopleAPage).Take(Limits.PeopleAPage)
            .Select(x => new PersonLine(x.Id, x.Name, x.Email, x.Role, x.Disabled, db.Tries.Where(t => t.AccountId == x.Id).Select(t => t.LastSeenAt).FirstOrDefault())).ToListAsync(cancel);
        return new PageOf<PersonLine>(rows, page, Limits.PeopleAPage, total);
    }

    public async Task<PersonView> GetAsync(Person actor, long id, CancellationToken cancel = default)
    {
        Check(actor);
        return await db.Accounts.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new PersonView(x.Id, x.Name, x.Email, x.Role, x.Disabled, x.TwoFactorAt != null,
                db.Tries.Where(t => t.AccountId == x.Id).Select(t => t.LastSeenAt).FirstOrDefault(), x.Version, x.Id == actor.Id))
            .SingleOrDefaultAsync(cancel) ?? throw new NotFoundException();
    }

    /// <exception cref="ConflictException">Somebody else has changed the person in the meantime.</exception>
    public Task SaveAsync(Person actor, long id, PersonInput input, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        return ChangeAsync(actor, id, async account =>
        {
            var name = PersonName.Read(input.Name);
            var email = EmailAddress.Read(input.Email);
            var role = input.Role is { } chosen && Enum.IsDefined(chosen) ? chosen : throw new RuleException("Rule.Role", "Role");
            db.Entry(account).Property(x => x.Version).OriginalValue = input.Version;
            if (role != AppRole.Administrator || input.Disabled)
            {
                await KeepOneAsync(account, cancel);
            }

            if (account.Name != name)
            {
                log.Add(LogAction.PersonChanged, Severity.Info, actor, name);
                account.Name = name;
            }

            if (account.Email != email)
            {
                await mails.AddNoteAsync(MailKind.EmailChanged, new Recipient(account.Email, name, account.Language), cancel, email);
                log.Add(LogAction.EmailChanged, Severity.Info, actor, account.Email, email);
                (account.Email, account.EmailKey) = (email, EmailAddress.Normalize(email));
            }

            if (account.Role != role)
            {
                log.Add(LogAction.RoleChanged, Severity.Info, actor, name, role.ToString());
                account.Role = role;
            }

            if (account.Disabled != input.Disabled)
            {
                log.Add(input.Disabled ? LogAction.PersonDisabled : LogAction.PersonEnabled, Severity.Info, actor, name);
                account.Disabled = input.Disabled;
                await sessions.EndAllAsync(id, cancel);
            }
        }, cancel);
    }

    /// <summary>The person can no longer come in. What they have done stays, also in the log.</summary>
    /// <returns>The name, for the note afterwards.</returns>
    public async Task<string> DeleteAsync(Person actor, long id, CancellationToken cancel = default)
    {
        var name = "";
        await ChangeAsync(actor, id, async account =>
        {
            await KeepOneAsync(account, cancel);
            name = account.Name;
            log.Add(LogAction.PersonDeleted, Severity.Info, actor, name);
            db.Accounts.Remove(account);
        }, cancel);
        return name;
    }

    /// <summary>A link with which the person sets a new password. It is shown once, and the administrator hands it over.</summary>
    /// <returns>The path of the link.</returns>
    public async Task<string> NewPasswordAsync(Person actor, long id, CancellationToken cancel = default)
    {
        var token = "";
        await ChangeAsync(actor, id, async account =>
        {
            token = await resets.MakeAsync(id, cancel);
            log.Add(LogAction.PasswordLinkMade, Severity.Info, actor, account.Name);
        }, cancel);
        return ResetService.PathOf(token);
    }

    /// <summary>For somebody who has lost the phone and the recovery codes.</summary>
    public Task RemoveTwoFactorAsync(Person actor, long id, CancellationToken cancel = default) => ChangeAsync(actor, id, async account =>
    {
        if (account.TwoFactorAt is null)
        {
            return;
        }

        await twoFactor.RemoveAsync(account, cancel);
        await sessions.EndAllAsync(id, cancel);
        log.Add(LogAction.TwoFactorRemoved, Severity.Info, actor, account.Name);
    }, cancel);

    private async Task ChangeAsync(Person actor, long id, Func<Account, Task> change, CancellationToken cancel)
    {
        Check(actor);
        if (id == actor.Id)
        {
            throw new ForbiddenException();
        }

        await using var work = await db.Database.BeginTransactionAsync(cancel);
        await PeopleLock.HoldAsync(db, cancel);
        await change(await gate.HoldAsync(id, cancel) ?? throw new NotFoundException());
        await db.SaveEmailAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
    }

    /// <summary>Somebody has to be able to manage the people afterwards, too.</summary>
    private async Task KeepOneAsync(Account account, CancellationToken cancel)
    {
        if (account is { Role: AppRole.Administrator, Disabled: false } && !await db.Accounts.AnyAsync(x => x.Id != account.Id && x.Role == AppRole.Administrator && !x.Disabled, cancel))
        {
            throw new RuleException("Rule.LastAdministrator", null);
        }
    }

    private static void Check(Person actor)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.Manage);
    }
}
