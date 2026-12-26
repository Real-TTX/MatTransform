using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Log;
using MatTransform.Core.Mail;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Log;
using MatTransform.Infrastructure.Mail;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.People;

/// <summary>An invitation nobody has taken yet.</summary>
/// <param name="Expired">The link no longer works. Inviting again makes a new one.</param>
public sealed record InvitationLine(long Id, string Email, string Name, AppRole Role, DateTime ExpiresAt, bool Expired);

/// <summary>An invitation has been made.</summary>
/// <param name="Path">The path of the link, when nobody else brings it: it is shown once.</param>
public sealed record InvitationMade(string Email, string? Path);

/// <summary>What the invited person sees.</summary>
public sealed record InvitationView(string Email, string Name);

/// <summary>Brings new people in: an administrator names address and role, the person opens the link and makes the account.</summary>
public sealed class InvitationService(AppDbContext db, SessionService sessions, MailQueue mails, LogWriter log, TimeProvider clock)
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<IReadOnlyList<InvitationLine>> ListAsync(Person actor, CancellationToken cancel = default)
    {
        Check(actor);
        var now = Now;
        return await db.Invitations.OrderBy(x => x.Email).Select(x => new InvitationLine(x.Id, x.Email, x.Name, x.Role, x.ExpiresAt, x.ExpiresAt <= now)).ToListAsync(cancel);
    }

    /// <summary>Invites somebody, or once more: then the link from before no longer works.</summary>
    public async Task<InvitationMade> InviteAsync(Person actor, string? name, string? email, AppRole? role, CancellationToken cancel = default)
    {
        Check(actor);
        var (called, address) = (PersonName.Read(name), EmailAddress.Read(email));
        var given = role is { } chosen && Enum.IsDefined(chosen) ? chosen : throw new RuleException("Rule.Role", "Role");
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        await PeopleLock.HoldAsync(db, cancel);
        var key = EmailAddress.Normalize(address);
        if (await db.Accounts.AnyAsync(x => x.EmailKey == key, cancel))
        {
            throw new RuleException("Rule.EmailTaken", "Email");
        }

        var invitation = await db.Invitations.SingleOrDefaultAsync(x => x.EmailKey == key, cancel) ?? db.Invitations.Add(new Invitation { EmailKey = key }).Entity;
        var token = Secrets.NewToken();
        (invitation.Email, invitation.Name, invitation.Role) = (address, called, given);
        (invitation.TokenHash, invitation.ExpiresAt) = (Secrets.Hash(token), Now.AddDays(Limits.InvitationDays));
        var path = "/invitation/" + token;
        var byMail = await mails.CanLinkAsync(cancel);
        if (byMail)
        {
            await mails.AddLinkAsync(MailKind.Invitation, new Recipient(address, called, actor.Language), path, invitation.ExpiresAt, cancel, actor.Name);
        }

        log.Add(LogAction.Invited, Severity.Info, actor, address, given.ToString());
        await db.SaveAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
        return new InvitationMade(address, byMail ? null : path);
    }

    /// <summary>The link no longer works.</summary>
    public async Task WithdrawAsync(Person actor, long id, CancellationToken cancel = default)
    {
        Check(actor);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        await PeopleLock.HoldAsync(db, cancel);
        var invitation = await db.Invitations.SingleOrDefaultAsync(x => x.Id == id, cancel) ?? throw new NotFoundException();
        db.Invitations.Remove(invitation);
        log.Add(LogAction.InvitationWithdrawn, Severity.Info, actor, invitation.Email);
        await db.SaveAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
    }

    /// <summary>The invitation behind a link, or nothing when it no longer works.</summary>
    public async Task<InvitationView?> FindAsync(string? token, CancellationToken cancel = default) => await RowAsync(token, cancel) is { } row ? new InvitationView(row.Email, row.Name) : null;

    /// <summary>Makes the account and signs it in. The link is used up with that.</summary>
    /// <returns>The token of the session.</returns>
    /// <exception cref="NotFoundException">The link no longer works.</exception>
    public async Task<string> AcceptAsync(string? token, string? name, string? password, string language, ClientInfo client, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        var seen = await RowAsync(token, cancel) ?? throw new NotFoundException();
        var called = PersonName.Read(name);
        Passwords.Demand(password, seen.Email);
        var hash = Passwords.Hash(password!); // takes long, so before anything is held

        await using var work = await db.Database.BeginTransactionAsync(cancel);
        await PeopleLock.HoldAsync(db, cancel);
        var invitation = await RowAsync(token, cancel) ?? throw new NotFoundException(); // withdrawn or used in the meantime
        var account = new Account
        {
            Name = called,
            Email = invitation.Email,
            EmailKey = invitation.EmailKey,
            Role = invitation.Role,
            Language = Languages.Read(language),
            PasswordHash = hash,
        };
        db.Accounts.Add(account);
        db.Invitations.Remove(invitation);
        await db.SaveEmailAsync(cancel);
        log.AddOwn(LogAction.Joined, Severity.Info, account);
        var opened = await sessions.StartAsync(account, false, client);
        await db.SaveChangesAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
        return opened;
    }

    private async Task<Invitation?> RowAsync(string? token, CancellationToken cancel)
    {
        if (string.IsNullOrEmpty(token))
        {
            return null;
        }

        var (hash, now) = (Secrets.Hash(token), Now);
        return await db.Invitations.AsNoTracking().SingleOrDefaultAsync(x => x.TokenHash == hash && x.ExpiresAt > now, cancel);
    }

    private static void Check(Person actor)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.Manage);
    }
}
