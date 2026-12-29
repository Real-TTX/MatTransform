using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace MatTransform.Infrastructure.Settings;

/// <summary>
/// Encrypts what the database must not show, with the keys in the data folder. The purposes are part of the encryption: whoever renames one can no longer read what is stored.
/// </summary>
public sealed class Vault(IDataProtectionProvider protection)
{
    internal const string Mail = "MatTransform.Mail";
    internal const string TwoFactor = "MatTransform.TwoFactor";

    internal string Close(string text, string purpose, params string[] more) => protection.CreateProtector(purpose, more).Protect(text);

    /// <returns>Nothing when it was closed for another purpose, or when the keys are gone.</returns>
    internal string? Open(string? closed, string purpose, params string[] more)
    {
        try
        {
            return closed is null ? null : protection.CreateProtector(purpose, more).Unprotect(closed);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
