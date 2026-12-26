namespace MatTransform.Core.Mail;

/// <summary>How the connection to a mail server is protected.</summary>
public enum MailSecurity
{
    /// <summary>TLS from the start on port 465, otherwise as soon as the server offers it.</summary>
    Auto,
    None,
    StartTls,
    Tls,
}

/// <summary>The server that takes our mails.</summary>
public sealed record MailServer(string Host, int Port, string? User, string? Password, string From, MailSecurity Security = MailSecurity.Auto);

/// <summary>The form of the connection. An empty password keeps the one that is stored.</summary>
/// <param name="Address">The address of MatTransform for links in mails, when the form asks for it as well.</param>
public sealed record MailInput(string? Host, int? Port, string? User, string? Password, string? From, string? Address = null);

/// <summary>How the connection stands, for the pages. The password is not in it.</summary>
/// <param name="Fixed">It comes from the settings of the installation and cannot be changed here.</param>
/// <param name="Waiting">So many mails have not got out yet although they were tried.</param>
/// <param name="Reason">Why the last one of them did not.</param>
/// <param name="Open">So many could still get out. They are lost when mail is disconnected.</param>
public sealed record MailView(MailServer? Server, bool HasPassword, bool Fixed, int Waiting, MailTrouble? Reason, int Open);
