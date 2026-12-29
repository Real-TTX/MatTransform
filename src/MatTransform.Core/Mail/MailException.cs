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

    /// <summary>The mail has waited for so long that its link no longer works.</summary>
    Late,

    /// <summary>Mail was disconnected before it got out.</summary>
    Off,

    /// <summary>The key in the data folder with which it was closed is gone.</summary>
    Unreadable,
}

/// <summary>A mail did not get out. The message is for the log of the program and leaves out what the server said: servers like to repeat the address.</summary>
/// <param name="status">The number in the answer of the server.</param>
public sealed class MailException(MailTrouble trouble, int? status = null, Exception? inner = null) : Exception(status is null ? trouble.ToString() : $"{trouble} {status}", inner)
{
    public MailTrouble Trouble { get; } = trouble;
}
