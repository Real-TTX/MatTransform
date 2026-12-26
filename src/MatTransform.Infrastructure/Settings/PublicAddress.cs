using System.Diagnostics.CodeAnalysis;
using MatTransform.Core;

namespace MatTransform.Infrastructure.Settings;

/// <summary>
/// The address under which people reach the app, for example https://prices.example.com. Links in mails begin with it, never with what a request says about itself: a stranger who
/// asks for a new password would otherwise choose where the link leads.
/// </summary>
/// <remarks>Whoever leaves out the beginning, as in prices.example.com, means https.</remarks>
public static class PublicAddress
{
    /// <exception cref="RuleException">It is no address for a link.</exception>
    public static string Read(string? text) => TryRead(text, out var address) ? address : throw new RuleException("Rule.Url", "Address");

    /// <param name="address">The address without a slash at its end.</param>
    public static bool TryRead(string? text, [NotNullWhen(true)] out string? address)
    {
        address = null;
        text = text?.Trim() ?? "";
        text = text.Contains("://", StringComparison.Ordinal) || !text.Contains('.', StringComparison.Ordinal) ? text : "https://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var url) || url.Scheme is not ("https" or "http") || (url.UserInfo + url.Query + url.Fragment).Length > 0)
        {
            return false;
        }

        address = url.AbsoluteUri.TrimEnd('/');
        return address.Length <= Limits.Url;
    }
}
