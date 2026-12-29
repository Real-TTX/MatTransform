using MatTransform.Core.Mail;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Jobs;
using MatTransform.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Mail;

/// <summary>To whom a mail goes, and in which language.</summary>
internal sealed record Recipient(string Email, string Name, string Language);

/// <summary>Takes in mails. They go out after the request, and again and again when the server is away.</summary>
public sealed class MailQueue(AppDbContext db, JobQueue jobs, MailConnection connection, SettingService settings, Vault vault)
{
    /// <summary>Whether a link can go out by mail: there has to be a server, and an address the link begins with.</summary>
    public async Task<bool> CanLinkAsync(CancellationToken cancel = default) => await connection.FindAsync(cancel) is not null && await settings.PublicUrlAsync(cancel) is not null;

    /// <summary>The link for a new password, only after <see cref="CanLinkAsync"/>. The caller saves.</summary>
    internal async Task AddPasswordLinkAsync(Recipient to, string path, DateTime until, CancellationToken cancel) =>
        Add(new MailNote(MailKind.PasswordLink, to.Email, to.Name, to.Language, await HomeAsync(cancel) + path, until, []));

    /// <summary>An invitation, only after <see cref="CanLinkAsync"/>. The caller saves.</summary>
    /// <param name="host">The name of whoever invites.</param>
    internal async Task AddInvitationAsync(long invitation, Recipient to, string path, DateTime until, string host, CancellationToken cancel) =>
        Add(new MailNote(MailKind.Invitation, to.Email, to.Name, to.Language, await HomeAsync(cancel) + path, until, [host]), invitation);

    /// <summary>The link of the invitation no longer works, so its mail does not go out any more.</summary>
    internal Task DropInvitationAsync(long invitation, CancellationToken cancel) => db.Jobs.Where(x => x.Kind == MailHandler.Name && x.Subject == invitation).ExecuteDeleteAsync(cancel);

    /// <summary>A note without a link. Without a mail server there is none. The caller saves.</summary>
    internal async Task AddNoteAsync(MailKind kind, Recipient to, CancellationToken cancel, params string[] values)
    {
        if (await connection.FindAsync(cancel) is not null)
        {
            Add(new MailNote(kind, to.Email, to.Name, to.Language, null, null, values));
        }
    }

    private async Task<string> HomeAsync(CancellationToken cancel) => await settings.PublicUrlAsync(cancel) ?? throw new InvalidOperationException("There is no address for a link.");

    /// <param name="invitation">The only mails about something that can be called off are invitations.</param>
    private void Add(MailNote note, long? invitation = null) => jobs.Add(MailHandler.Name, MailHandler.Name, invitation, note.Close(vault));
}
