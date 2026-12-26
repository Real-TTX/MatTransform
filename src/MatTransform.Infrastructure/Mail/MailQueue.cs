using MatTransform.Core.Mail;
using MatTransform.Infrastructure.Jobs;
using MatTransform.Infrastructure.Settings;

namespace MatTransform.Infrastructure.Mail;

/// <summary>To whom a mail goes, and in which language.</summary>
internal sealed record Recipient(string Email, string Name, string Language);

/// <summary>Takes in mails. They go out after the request, and again and again when the server is away.</summary>
public sealed class MailQueue(JobQueue jobs, MailConnection connection, SettingService settings, Vault vault)
{
    /// <summary>Whether a link can go out by mail: there has to be a server, and an address the link begins with.</summary>
    public async Task<bool> CanLinkAsync(CancellationToken cancel = default) => await connection.FindAsync(cancel) is not null && await settings.PublicUrlAsync(cancel) is not null;

    /// <summary>A mail with a link, only after <see cref="CanLinkAsync"/>. The caller saves.</summary>
    internal async Task AddLinkAsync(MailKind kind, Recipient to, string path, DateTime until, CancellationToken cancel, params string[] values)
    {
        var home = await settings.PublicUrlAsync(cancel) ?? throw new InvalidOperationException("There is no address for a link.");
        Add(new MailNote(kind, to.Email, to.Name, to.Language, home + path, until, values));
    }

    /// <summary>A note without a link. Without a mail server there is none. The caller saves.</summary>
    internal async Task AddNoteAsync(MailKind kind, Recipient to, CancellationToken cancel, params string[] values)
    {
        if (await connection.FindAsync(cancel) is not null)
        {
            Add(new MailNote(kind, to.Email, to.Name, to.Language, null, null, values));
        }
    }

    private void Add(MailNote note) => jobs.Add(MailHandler.Name, MailHandler.Name, null, note.Close(vault));
}
