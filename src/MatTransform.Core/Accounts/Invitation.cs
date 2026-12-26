using MatTransform.Core.Common;
using MatTransform.Core.Rights;

namespace MatTransform.Core.Accounts;

/// <summary>Somebody may make an account with this address. One for each address: a new one replaces the one before.</summary>
public class Invitation : AuditableEntity
{
    public string Email { get; set; } = string.Empty;
    public string EmailKey { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public AppRole Role { get; set; }
    public byte[] TokenHash { get; set; } = [];
    public DateTime ExpiresAt { get; set; }
}
