using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Jobs;
using MatTransform.Core.Log;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Log;
using MatTransform.Infrastructure.Mail;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.People;

/// <summary>How the mail with an invitation stands.</summary>
public enum InvitationMail
{
    /// <summary>It has got out or is about to, or the link was handed over.</summary>
    Fine,

    /// <summary>It did not get out yet, and is tried again.</summary>
    Waiting,

    /// <summary>It will not get out any more.</summary>
    Failed,
}

/// <summary>An invitation nobody has taken yet.</summary>
/// <param name="Expired">The link no longer works. Inviting again makes a new one.</param>
public sealed record InvitationLine(long Id, string Email, string Name, AppRole Role, DateTime ExpiresAt, bool Expired, InvitationMail Mail);

/// <summary>An invitation has been made.</summary>
/// <param name="Path">The path of the link, when no mail brings it: it is shown once.</param>
public sealed record InvitationMade(string Name, string Email, string? Path);

/// <summary>What the invited person sees.</summary>
public sealed record InvitationView(string Email, string Name);

/// <summary>Brings new people in: an administrator names address and role, the person opens the link and makes the account.</summary>
public sealed class InvitationService(AppDbContext db, SessionService sessions, MailQueue mails, LogWriter log, TimeProvider clock)
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <param name="search">Part of a name or an address.</param>
    public async Task<IReadOnlyList<InvitationLine>> ListAsync(Person actor, string? search, CancellationToken cancel = default)
    {
        Check(actor);
        var now = Now;
        var invitations = db.Invitations.AsQueryable();
        if (SearchPattern.Of(search) is { } word)
        {
            invitations = invitations.Where(x => EF.Functions.ILike(x.Name, word, SearchPattern.Escape) || EF.Functions.ILike(x.Email, word, SearchPattern.Escape));
        }

        var late = db.Jobs.Where(x => x.Kind == MailHandler.Name && x.Error != null);
        return await invitations.OrderBy(x => x.Name).ThenBy(x => x.Id).Select(x => new InvitationLine(x.Id, x.Email, x.Name, x.Role, x.ExpiresAt, x.ExpiresAt <= now,
            late.Any(mail => mail.Subject == x.Id && mail.State == JobState.Failed) ? InvitationMail.Failed : late.Any(mail => mail.Subject == x.Id) ? InvitationMail.Waiting : InvitationMail.Fine)).ToListAsync(cancel);
    }

    public async Task<InvitationLine> GetAsync(Person actor, long id, CancellationToken cancel = default) =>
        (await ListAsync(actor, null, cancel)).SingleOrDefault(line => line.Id == id) ?? throw new NotFoundException();

    /// <summary>Invites somebody, or once more: then the link from before no longer works.</summary>
    public async Task<InvitationMade> InviteAsync(Person actor, string? name, string? email, AppRole? role, CancellationToken cancel = default)
    {
        Check(actor);
        var (called, address) = (PersonName.Read(name), EmailAddress.Read(email));
        var given = role is { } chosen && Enum.IsDefined(chosen) ? chosen : throw new RuleException("Rule.Role", "Role");
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        await PeopleLock.HoldAsync(db, actor, cancel);
        var key = EmailAddress.Normalize(address);
        if (await db.Accounts.AnyAsync(x => x.EmailKey == key, cancel))
        {
            throw new RuleException("Rule.EmailTaken", "Email");
        }

        var invitation = await db.Invitations.SingleOrDefaultAsync(x => x.EmailKey == key, cancel) ?? db.Invitations.Add(new Invitation { EmailKey = key }).Entity;
        (invitation.Email, invitation.Name, invitation.Role) = (address, called, given);
        var path = await RenewAsync(invitation, cancel);
        var byMail = await mails.CanLinkAsync(cancel);
        if (byMail)
        {
            await mails.AddInvitationAsync(invitation.Id, new Recipient(address, called, actor.Language), path, invitation.ExpiresAt, actor.Name, cancel);
        }

        log.Add(LogAction.Invited, Severity.Info, actor, address, given.ToString());
        await db.SaveAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
        return new InvitationMade(called, address, byMail ? null : path);
    }

    /// <summary>A new link to hand over, when the mail does not get out. The one in the mail no longer works.</summary>
    public async Task<InvitationMade> MakeLinkAsync(Person actor, long id, CancellationToken cancel = default)
    {
        Check(actor);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        await PeopleLock.HoldAsync(db, actor, cancel);
        var invitation = await db.Invitations.SingleOrDefaultAsync(x => x.Id == id, cancel) ?? throw new NotFoundException();
        var path = await RenewAsync(invitation, cancel);
        log.Add(LogAction.InvitationLinkMade, Severity.Info, actor, invitation.Email);
        await db.SaveAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
        return new InvitationMade(invitation.Name, invitation.Email, path);
    }

    /// <summary>The link no longer works.</summary>
    public async Task WithdrawAsync(Person actor, long id, CancellationToken cancel = default)
    {
        Check(actor);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        await PeopleLock.HoldAsync(db, actor, cancel);
        var invitation = await db.Invitations.SingleOrDefaultAsync(x => x.Id == id, cancel) ?? throw new NotFoundException();
        await mails.DropInvitationAsync(id, cancel);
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
        await mails.DropInvitationAsync(invitation.Id, cancel);
        await db.SaveEmailAsync(cancel);
        log.AddOwn(LogAction.Joined, Severity.Info, account);
        var opened = await sessions.StartAsync(account, false, client);
        await db.SaveChangesAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
        return opened;
    }

    /// <summary>A new link and seven more days. The link from before no longer works, so its mail need not go out either.</summary>
    /// <returns>The path of the link.</returns>
    private async Task<string> RenewAsync(Invitation invitation, CancellationToken cancel)
    {
        var token = Secrets.NewToken();
        (invitation.TokenHash, invitation.ExpiresAt) = (Secrets.Hash(token), Now.AddDays(Limits.InvitationDays));
        await db.SaveAsync(cancel);
        await mails.DropInvitationAsync(invitation.Id, cancel);
        return "/invitation/" + token;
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
