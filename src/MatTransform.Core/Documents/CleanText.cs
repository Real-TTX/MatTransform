using System.Text;

namespace MatTransform.Core.Documents;

/// <summary>Takes out of a text what the database or a file cannot hold.</summary>
public static class CleanText
{
    private const char Unknown = '\uFFFD';

    /// <summary>Control characters become blanks, only a tab and the end of a line stay. Half a pair of characters becomes the sign for an unknown one.</summary>
    public static string Of(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!text.Any(c => char.IsControl(c) || char.IsSurrogate(c)))
        {
            return text;
        }

        var clean = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                clean.Append(text, i++, 2);
            }
            else if (text[i] != '\r' || i + 1 == text.Length || text[i + 1] != '\n') // browsers send two characters for the end of a line
            {
                clean.Append(char.IsSurrogate(text[i]) ? Unknown : text[i] is '\t' or '\n' || !char.IsControl(text[i]) ? text[i] : ' ');
            }
        }

        return clean.ToString();
    }

    /// <summary>What was typed into a field of one line, without blanks at the ends. Nothing when there is nothing.</summary>
    public static string? Line(string? typed) => Lines(typed)?.Replace('\t', ' ').Replace('\n', ' ');

    /// <summary>The same for several lines.</summary>
    public static string? Lines(string? typed) => string.IsNullOrWhiteSpace(typed) ? null : Of(typed).Trim();

    /// <summary>The beginning of a text that is too long to show, never with half a character at its end.</summary>
    public static string Cut(string text, int most)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Length <= most ? text : text[..(char.IsHighSurrogate(text[most - 1]) ? most - 1 : most)].TrimEnd() + "…";
    }
}
