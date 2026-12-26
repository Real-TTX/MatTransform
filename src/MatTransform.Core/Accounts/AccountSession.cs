namespace MatTransform.Core.Accounts;

/// <summary>An open session. The cookie holds a random token, the table its hash.</summary>
public class AccountSession
{
    public long Id { get; set; }
    public long AccountId { get; set; }
    public Account? Account { get; set; }
    public byte[] TokenHash { get; set; } = [];
    public DateTime CreateDate { get; set; }

    /// <summary>When the password was typed last.</summary>
    public DateTime PasswordAt { get; set; }
    public DateTime LastSeenAt { get; set; }
    public DateTime ExpiresAt { get; set; }

    /// <summary>"Stay signed in" was ticked.</summary>
    public bool Persistent { get; set; }

    /// <summary>The password was right, the code of the authenticator app is missing.</summary>
    public bool NeedsCode { get; set; }
    public string? IpAddress { get; set; }
    public string? UserAgent { get; set; }
}
