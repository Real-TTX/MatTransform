namespace MatTransform.Core.Mail;

/// <summary>Why a mail did not get out. Each has its sentence <c>MailTrouble.&lt;name&gt;</c>.</summary>
public enum MailTrouble
{
    /// <summary>It does not answer, or there is no such server.</summary>
    Server,

    /// <summary>It is not the server it claims to be.</summary>
    Certificate,

    /// <summary>It would send the password through the internet for everybody to read.</summary>
    Open,

    /// <summary>User or password are wrong.</summary>
    SignIn,

    /// <summary>It does not send for this sender.</summary>
    Sender,

    /// <summary>It does not know the address the mail goes to, or does not like it. The other mails are not concerned.</summary>
    Recipient,

    /// <summary>It has answered no, for another reason.</summary>
    Refused,
}

/// <summary>A mail did not get out.</summary>
/// <param name="answer">What the server said, for the log of the program.</param>
public sealed class MailException(MailTrouble trouble, string answer, Exception? inner = null) : Exception($"{trouble}: {answer}", inner)
{
    public MailTrouble Trouble { get; } = trouble;
}
