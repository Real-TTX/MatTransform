namespace MatTransform.Core.Accounts;

/// <summary>
/// Wrong tries at an account, and when its person was here last. They have a row of their own: neither a stranger who mistypes a password nor a visit is a change of the
/// account. The first try or visit makes the row.
/// </summary>
public class AccountTries
{
    public long AccountId { get; set; }

    public int FailedSignIns { get; set; }
    public DateTime? LockedUntil { get; set; }

    /// <summary>Wrong codes count apart from wrong passwords: whoever knows the password must not get new tries at the code with it.</summary>
    public int FailedCodes { get; set; }
    public DateTime? CodesLockedUntil { get; set; }

    /// <summary>The time step of the last code, so that a code works once.</summary>
    public long TwoFactorStep { get; set; }

    /// <summary>To within some minutes. It stays when the session has ended.</summary>
    public DateTime? LastSeenAt { get; set; }
}
