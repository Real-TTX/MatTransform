using System.Diagnostics.CodeAnalysis;
using System.Net.Mail;
using MatTransform.Core;

namespace MatTransform.Infrastructure.Accounts;

/// <summary>An address as people type it, and the form in which it is compared.</summary>
internal static class EmailAddress
{
    public static bool TryRead(string? text, [NotNullWhen(true)] out string? email)
    {
        email = text?.Trim();
        if (string.IsNullOrEmpty(email) || email.Length > Limits.Email || email.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c is '<' or '>' or ',' or ';' or '"')
            || !MailAddress.TryCreate(email, out var parsed) || parsed.Address != email || !IsDomain(parsed.Host))
        {
            email = null;
            return false;
        }

        return true;
    }

    /// <exception cref="RuleException">It is no address.</exception>
    public static string Read(string? text, string field = "Email") => TryRead(text, out var email) ? email : throw new RuleException("Rule.Email", field);

    public static string Normalize(string email) => email.Trim().ToLowerInvariant();

    /// <summary>A name like example.com, not the number of a computer.</summary>
    private static bool IsDomain(string host) => host.Contains('.', StringComparison.Ordinal) && !host.EndsWith('.') && Uri.CheckHostName(host) == UriHostNameType.Dns;
}
