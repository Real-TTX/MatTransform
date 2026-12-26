namespace MatTransform.Core.Accounts;

/// <summary>Lets somebody in once who has lost the authenticator app. Only the hash is kept.</summary>
public class RecoveryCode
{
    public long Id { get; set; }
    public long AccountId { get; set; }
    public byte[] CodeHash { get; set; } = [];
    public DateTime? UsedAt { get; set; }
}
