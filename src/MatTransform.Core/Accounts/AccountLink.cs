namespace MatTransform.Core.Accounts;

/// <summary>A link with which somebody sets a new password, once.</summary>
public class AccountLink
{
    public long Id { get; set; }
    public long AccountId { get; set; }
    public Account? Account { get; set; }
    public byte[] TokenHash { get; set; } = [];

    /// <summary>An administrator has made it and hands it over. Otherwise it goes out by mail.</summary>
    public bool ByAdmin { get; set; }
    public DateTime CreateDate { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
}
