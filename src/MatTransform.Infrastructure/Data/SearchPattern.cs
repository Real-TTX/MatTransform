using System.Text.RegularExpressions;

namespace MatTransform.Infrastructure.Data;

/// <summary>Makes a pattern for <c>ILike</c> out of what somebody has typed into a search field.</summary>
internal static class SearchPattern
{
    public const string Escape = @"\";

    /// <summary>Finds the word anywhere in a text. The signs of a pattern mean themselves, and control characters are left out: the database refuses some of them.</summary>
    /// <returns>Nothing when there is nothing to search for.</returns>
    public static string? Of(string? typed)
    {
        var word = string.Concat((typed ?? "").Where(c => !char.IsControl(c))).Trim();
        return word.Length == 0 ? null : $"%{Regex.Replace(word, @"[\\%_]", @"\$0")}%";
    }
}
