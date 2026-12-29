namespace MatTransform.Core.Log;

/// <summary>A line of the log. It keeps no sentence but what happened and to whom, so that everybody reads it in their own language.</summary>
public class LogEntry
{
    public long Id { get; set; }
    public DateTime CreateDate { get; set; }
    public Severity Level { get; set; }
    public LogAction Action { get; set; }

    /// <summary>What goes into the places of the sentence.</summary>
    public IReadOnlyList<string> Values { get; set; } = [];
    public long? AccountId { get; set; }

    /// <summary>The delivery it is about; the line stays when that is deleted.</summary>
    public long? DeliveryId { get; set; }

    /// <summary>The same for a profile.</summary>
    public long? ProfileId { get; set; }

    /// <summary>The name the person had then; it stays when the account is deleted. Empty: MatTransform itself.</summary>
    public string? ActorName { get; set; }

    /// <summary>The address the person had then: everybody may choose any name, but an address belongs to one account.</summary>
    public string? ActorEmail { get; set; }
}

/// <summary>How bad it is. The numbers are stored.</summary>
public enum Severity
{
    Info = 0,
    Warning = 1,
    Error = 2,
}

/// <summary>What can happen. The names are stored, and each has its sentence <c>Log.&lt;name&gt;</c>.</summary>
public enum LogAction
{
    FirstAccount,
    Invited,
    InvitationLinkMade,
    InvitationWithdrawn,
    Joined,
    PersonChanged,
    RoleChanged,
    PersonDisabled,
    PersonEnabled,
    PersonDeleted,
    PasswordLinkMade,
    PasswordLinkAsked,
    PasswordReset,
    PasswordChanged,
    PasswordLocked,
    EmailChanged,
    TwoFactorOn,
    TwoFactorOff,
    TwoFactorRemoved,
    RecoveryCodesMade,
    RecoveryCodeUsed,
    CodesLocked,
    MailConnected,
    MailDisconnected,
    MailFailed,
    AddressChanged,
    SampleMade,
    TargetAdded,
    TargetChanged,
    TargetDeleted,
    FieldAdded,
    FieldChanged,
    FieldDeleted,
    FieldsSorted,
    WordAdded,
    WordChanged,
    WordDeleted,
    WordsSorted,
    OutputAdded,
    OutputChanged,
    OutputDeleted,
    OutputsSorted,
    RuleAdded,
    RuleChanged,
    RuleDeleted,
    FileImported,
    FileRead,
    FileUnreadable,
    FileFailed,
    FileRetried,
    DeliveryDeleted,
    ProfileBegun,
    ProfileChosen,
    ProfileReleased,

    /// <summary>The profile of a list was deleted.</summary>
    ProfileGone,
    ProfileSaved,
    ProfileRecognised,
    ColumnMissing,
    ProfileChanged,
    ProfileDeleted,
    QuestionAnswered,
    OutputKept,
    CalculatedAgain,
    Calculated,
    CalculationFailed,
    FilesWritten,
    BackupMade,
    BackupFailed,

    /// <summary>It holds fewer versions than usual, because it would have become too large.</summary>
    BackupShort,

    /// <summary>A damaged profile is not in it.</summary>
    BackupWithout,
    BackupDeleted,
    BackupRestored,
    ProfileDownloaded,
    KeepChanged,

    /// <summary>Old deliveries were deleted, as it stands in the settings.</summary>
    DeliveriesCleared,

    /// <summary>Whoever runs the server has made a link for a new password there.</summary>
    PasswordLinkInShell,
}
