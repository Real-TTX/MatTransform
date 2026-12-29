namespace MatTransform.Core.Mail;

/// <summary>The mails of MatTransform. Each has its texts <c>Mail.&lt;name&gt;.Subject</c>, <c>.Text</c> and, if it leads somewhere, <c>.Button</c> and <c>.After</c>. The names are stored.</summary>
public enum MailKind
{
    Test,
    Invitation,
    PasswordLink,
    PasswordChanged,
    EmailChanged,
    TwoFactorOff,
    BackupFailed,
}
