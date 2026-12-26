using MatTransform.Core.Mail;

namespace MatTransform.Infrastructure.Mail;

/// <summary>A mail as it goes out.</summary>
/// <param name="Id">Stays the same when the mail is tried again, so that a mailbox can notice it.</param>
public sealed record Letter(string Id, string To, string Name, string Subject, string Text, string Html);

/// <summary>Hands a mail over to a server.</summary>
public interface IMailTransport
{
    /// <exception cref="MailException">It did not get out.</exception>
    Task SendAsync(MailServer server, Letter letter, CancellationToken cancel);
}
