using System.Reflection;
using MatTransform.Core;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace MatTransform.Infrastructure.Accounts;

/// <summary>Hashes passwords (PBKDF2 with SHA-512) and says which ones are too weak.</summary>
internal static class Passwords
{
    private static readonly object Nobody = new();
    private static readonly PasswordHasher<object> Hasher = new(Options.Create(new PasswordHasherOptions { IterationCount = 210_000 }));
    private static readonly Lazy<string> Unknown = new(() => Hash(Secrets.NewToken()));
    private static readonly Lazy<HashSet<string>> Common = new(ReadCommon);

    public static string Hash(string password) => Hasher.HashPassword(Nobody, password);

    /// <summary>Whether it is the password. Without a hash (no such account) it is not, but that takes as long, so that the time does not give the address away.</summary>
    public static bool Check(string? hash, string? password)
    {
        var typed = password is { Length: <= Limits.Password } ? password : "";
        return Hasher.VerifyHashedPassword(Nobody, hash ?? Unknown.Value, typed) != PasswordVerificationResult.Failed && hash is not null;
    }

    /// <exception cref="RuleException">The password is too weak.</exception>
    public static void Demand(string? password, string email, string field = "Password")
    {
        if (string.IsNullOrEmpty(password) || password.Length < Limits.MinPassword)
        {
            throw new RuleException("Rule.PasswordShort", field, Limits.MinPassword);
        }

        if (password.Length > Limits.Password)
        {
            throw new RuleException("Rule.TooLong", field, Limits.Password);
        }

        var plain = password.ToLowerInvariant();
        var name = EmailAddress.Normalize(email);
        var local = name.Split('@')[0];
        if (Common.Value.Contains(plain) || plain.Distinct().Count() < 4 || plain == name || (local.Length >= 5 && plain.Contains(local, StringComparison.Ordinal) && plain.Length < local.Length + 6)
            || IsRow(plain))
        {
            throw new RuleException("Rule.PasswordWeak", field);
        }
    }

    /// <summary>Like 1234567890 or abcdefghij.</summary>
    private static bool IsRow(string text)
    {
        var up = 0;
        var down = 0;
        for (var i = 1; i < text.Length; i++)
        {
            up += text[i] - text[i - 1] == 1 ? 1 : 0;
            down += text[i] - text[i - 1] == -1 ? 1 : 0;
        }

        return Math.Max(up, down) >= text.Length - 3;
    }

    private static HashSet<string> ReadCommon()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("MatTransform.Infrastructure.Accounts.common-passwords.txt")
            ?? throw new InvalidOperationException("The list of passwords is missing.");
        using var reader = new StreamReader(stream);
        return [.. reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
    }
}
