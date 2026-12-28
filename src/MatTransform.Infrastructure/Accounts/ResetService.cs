using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Log;
using MatTransform.Core.Mail;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Log;
using MatTransform.Infrastructure.Mail;
using MatTransform.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Accounts;

/// <summary>A new password for somebody who has forgotten it: with a link that comes by mail or from an administrator. The link lasts an hour and works once.</summary>
public sealed class ResetService(AppDbContext db, CurrentAccount current, PasswordGate gate, SessionService sessions, MailQueue mails, SettingService settings, LogWriter log, TimeProvider clock)
{
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>Whether somebody can ask for a link: it needs a mail server and an address the link begins with.</summary>
    public Task<bool> IsOpenAsync(CancellationToken cancel = default) => mails.CanLinkAsync(cancel);

    /// <summary>Sends a link when there is an account with this address. The caller says the same either way, and takes the same time.</summary>
    public async Task AskAsync(string? email, CancellationToken cancel = default)
    {
        if (EmailAddress.TryRead(email, out var address) && await mails.CanLinkAsync(cancel))
        {
            await SendAsync(EmailAddress.Normalize(address), cancel);
        }
    }

    /// <summary>Whether the link still works. Looking does not use it up: some mail programs open every link before the person does.</summary>
    public async Task<bool> WorksAsync(string? token, CancellationToken cancel = default) => await FindAsync(token, cancel) is not null;

    /// <summary>Sets the password and signs in. All other sessions end, and all other links.</summary>
    /// <returns>The token of the session. With a second factor the code is still missing: the link does not replace it.</returns>
    /// <exception cref="NotFoundException">The link no longer works.</exception>
    public async Task<string> ResetAsync(string? token, string? password, ClientInfo client, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        var found = await FindAsync(token, cancel) ?? throw new NotFoundException();
        Passwords.Demand(password, found.Account!.Email);
        var hash = Passwords.Hash(password!); // takes long, so before anything is held

        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var tries = await gate.HoldTriesAsync(found.AccountId, cancel);
        var account = await gate.HoldAsync(found.AccountId, cancel);
        if (account is null || tries is null || await FindAsync(token, cancel) is null) // two clicks at the same moment: the second one finds it used
        {
            throw new NotFoundException();
        }

        current.Id = account.Id;
        account.PasswordHash = hash;
        (tries.FailedSignIns, tries.LockedUntil) = (0, null); // the count of the codes stays
        await EndLinksAsync(account.Id, cancel);
        await sessions.EndAllAsync(account.Id, cancel);
        var opened = await sessions.StartAsync(account, false, client);
        log.AddOwn(LogAction.PasswordReset, Severity.Info, account);
        await mails.AddNoteAsync(MailKind.PasswordChanged, new Recipient(account.Email, account.Name, account.Language), cancel);
        await db.SaveAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
        return opened;
    }

    /// <summary>
    /// No link of the account works any more. Belongs to every change that shuts somebody out: whoever reads the old mailbox would otherwise come in with a link from before.
    /// </summary>
    internal Task EndLinksAsync(long account, CancellationToken cancel)
    {
        var now = Now;
        return db.Links.Where(x => x.AccountId == account && x.UsedAt == null).ExecuteUpdateAsync(set => set.SetProperty(x => x.UsedAt, now), cancel);
    }

    /// <summary>A link that an administrator hands over; one from before no longer works. The account is held. The caller saves.</summary>
    internal async Task<string> MakeAsync(long account, CancellationToken cancel)
    {
        await db.Links.Where(x => x.AccountId == account && x.ByAdmin && x.UsedAt == null).ExecuteDeleteAsync(cancel);
        return Add(account, byAdmin: true);
    }

    /// <summary>The same for whoever runs the server, when no administrator can sign in any more. It asks for no right: only a shell on the server comes here, and that can do everything anyway.</summary>
    /// <returns>The link, or only its path when nobody has said what the app is called outside. Nothing when there is no account with this address that may sign in.</returns>
    public async Task<string?> MakeInShellAsync(string? email, CancellationToken cancel = default)
    {
        if (!EmailAddress.TryRead(email, out var address))
        {
            return null;
        }

        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var account = await db.Accounts.FromSql($"""select *, xmin from "Account" where "EmailKey" = {EmailAddress.Normalize(address)} and not "Disabled" for update""").AsNoTracking().SingleOrDefaultAsync(cancel);
        if (account is null)
        {
            return null;
        }

        var token = await MakeAsync(account.Id, cancel);
        log.Add(LogAction.PasswordLinkInShell, Severity.Warning, null, account.Name);
        await db.SaveChangesAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
        return await settings.PublicUrlAsync(cancel) + PathOf(token);
    }

    internal static string PathOf(string token) => "/reset?token=" + token;

    private async Task SendAsync(string emailKey, CancellationToken cancel)
    {
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var account = await db.Accounts.FromSql($"""select *, xmin from "Account" where "EmailKey" = {emailKey} and not "Disabled" for update""").AsNoTracking().SingleOrDefaultAsync(cancel);
        var from = Now - Hour;
        if (account is null || await db.Links.CountAsync(x => x.AccountId == account.Id && !x.ByAdmin && x.CreateDate > from, cancel) >= Limits.LinksAnHour)
        {
            return;
        }

        var to = new Recipient(account.Email, account.Name, account.Language);
        await mails.AddPasswordLinkAsync(to, PathOf(Add(account.Id, byAdmin: false)), Now + Hour, cancel);
        log.Add(LogAction.PasswordLinkAsked, Severity.Info, null, account.Email); // whoever has asked need not be the one
        await db.SaveChangesAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
    }

    private string Add(long account, bool byAdmin)
    {
        var token = Secrets.NewToken();
        db.Links.Add(new AccountLink { AccountId = account, TokenHash = Secrets.Hash(token), ByAdmin = byAdmin, CreateDate = Now, ExpiresAt = Now + Hour });
        return token;
    }

    private async Task<AccountLink?> FindAsync(string? token, CancellationToken cancel)
    {
        if (string.IsNullOrEmpty(token))
        {
            return null;
        }

        var (hash, now) = (Secrets.Hash(token), Now);
        return await db.Links.AsNoTracking().Include(x => x.Account).SingleOrDefaultAsync(x => x.TokenHash == hash && x.UsedAt == null && x.ExpiresAt > now && !x.Account!.Disabled, cancel);
    }
}
