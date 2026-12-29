using MatTransform.Core.Common;
using MatTransform.Core.Rights;

namespace MatTransform.Core.Accounts;

/// <summary>Somebody who can sign in. The e-mail address is the name of the account, unique without regard to case.</summary>
public class Account : AuditableEntity
{
    public string Email { get; set; } = string.Empty;

    /// <summary>The address in lower case, for finding and for the unique index.</summary>
    public string EmailKey { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;
    public AppRole Role { get; set; }
    public string Language { get; set; } = Languages.German;

    /// <summary>One of <see cref="Themes"/>; empty follows the system.</summary>
    public string? Theme { get; set; }

    public string? PasswordHash { get; set; }
    public bool Disabled { get; set; }

    /// <summary>The key of the authenticator app, encrypted. Set up but not confirmed while <see cref="TwoFactorAt"/> is empty.</summary>
    public string? TwoFactorSecret { get; set; }
    public DateTime? TwoFactorAt { get; set; }

    public uint Version { get; set; }
}
