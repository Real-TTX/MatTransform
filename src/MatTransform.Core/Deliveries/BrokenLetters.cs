using System.Text.RegularExpressions;

namespace MatTransform.Core.Deliveries;

/// <summary>Finds words whose umlauts were lost on the way to the supplier's file: "KÃ¼bel", and "K?bel". The file itself is in order, so its reader notices nothing.</summary>
internal static partial class BrokenLetters
{
    /// <returns>The first of them; nothing when there is none.</returns>
    public static string? Find(string text) => text.AsSpan().IndexOfAny("ÃÂâ?") >= 0 && Word().Match(text) is { Success: true } found ? found.Value : null;

    /// <summary>
    /// UTF-8 that was read as Latin-1 or Windows-1252: an "Ã" or "Â" with one of the signs that make up its second half, or the beginning of a "€" or a quotation mark. Or a question mark
    /// between two letters, but not in an address like "/list?id=7".
    /// </summary>
    [GeneratedRegex(@"(?<!\S)\S*?([ÃÂ][\u0080-\u00BF€‚ƒ„…†‡ˆ‰Š‹ŒŽ‘’“”•–—˜™š›œžŸ]|â[‚€])\S*|(?<!\S)(?=\S*?\p{L}\?\p{L})[^\s/=&:]+(?!\S)")]
    private static partial Regex Word();
}
