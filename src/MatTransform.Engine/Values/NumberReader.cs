using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MatTransform.Engine.Values;

/// <summary>How numbers are written: 1.249,50 or 1,249.50.</summary>
public enum NumberStyle
{
    German,
    English,
}

/// <summary>What a text says about the way numbers are written.</summary>
public enum NumberEvidence
{
    /// <summary>No number at all.</summary>
    None,

    /// <summary>A number that is the same in both styles: 120.</summary>
    Plain,
    German,
    English,

    /// <summary>A number that means something else in each style: 1.234.</summary>
    Either,
}

/// <summary>
/// Reads numbers strictly. A text that does not fit the style is a problem and never a guess: 1.234 is one thousand two hundred and thirty-four in a German column,
/// and 1,00 is one, not a hundred.
/// </summary>
public static partial class NumberReader
{
    private const int LongestNumber = 64;

    public static Outcome Read(string text, NumberStyle style)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            return Value.Empty;
        }

        if (TryRead(trimmed, style, out var number, out var tooBig))
        {
            return Value.Of(number);
        }

        if (tooBig)
        {
            return Outcome.Bad(ProblemCode.NumberTooBig, trimmed);
        }

        var other = style == NumberStyle.German ? NumberStyle.English : NumberStyle.German;
        return !TryRead(trimmed, other, out _, out _)
            ? Outcome.Bad(ProblemCode.NotANumber, trimmed)
            : Outcome.Bad(other == NumberStyle.English ? ProblemCode.EnglishNumber : ProblemCode.GermanNumber, trimmed);
    }

    /// <summary>
    /// A number that somebody has typed. Here 12,50 and 12.50 are both fine; only 1.234 means two things, one thousand two hundred and thirty-four in the German style.
    /// </summary>
    /// <param name="first">The style that wins then: the one of the person, as far as it is known.</param>
    public static Outcome ReadTyped(string text, NumberStyle first = NumberStyle.German)
    {
        var read = Read(text, first);
        return read.Problem?.Code is ProblemCode.EnglishNumber or ProblemCode.GermanNumber ? Read(text, first == NumberStyle.German ? NumberStyle.English : NumberStyle.German) : read;
    }

    public static NumberEvidence Evidence(string text)
    {
        var trimmed = text.Trim();
        var german = TryRead(trimmed, NumberStyle.German, out var asGerman, out _);
        var english = TryRead(trimmed, NumberStyle.English, out var asEnglish, out _);
        return (german, english) switch
        {
            (false, false) => NumberEvidence.None,
            (true, false) => NumberEvidence.German,
            (false, true) => NumberEvidence.English,
            _ => asGerman == asEnglish ? NumberEvidence.Plain : NumberEvidence.Either,
        };
    }

    /// <summary>The number in "2,49 €", "EUR 12.50" or "310 g". A text with anything else around the number, like F-4410 or 160 x 80, comes back as it is.</summary>
    internal static string WithoutUnit(string text) => NumberInText.Find(text) is { Alone: true, Unclear: false } found ? found.Number : text;

    private static bool TryRead(string text, NumberStyle style, out decimal number, out bool tooBig)
    {
        number = 0;
        tooBig = false;
        if (text.Length is 0 or > LongestNumber || !(style == NumberStyle.German ? German() : English()).IsMatch(text))
        {
            return false;
        }

        var point = style == NumberStyle.German ? ',' : '.';
        var plain = new StringBuilder(text.Length + 1);
        var negative = false;
        foreach (var c in text)
        {
            if (char.IsAsciiDigit(c))
            {
                plain.Append(c);
            }
            else if (c == point)
            {
                plain.Append('.');
            }
            else if (c is '-' or '\u2212' or '\u2013')
            {
                negative = true;
            }
        }

        if (!decimal.TryParse(plain.ToString(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out number))
        {
            tooBig = true;
            return false;
        }

        number = negative ? -number : number;
        return true;
    }

    // A sign in front, also a long dash, or a minus behind (some systems write 12,50-), groups of three with one and the same separator, then the decimals.
    // A group never follows a zero: 0.125 is an eighth in every column, and nobody writes 125 like that.
    [GeneratedRegex(@"^(?=.*[0-9])(?:[+\-\u2212\u2013](?!.*-$))?(?:[1-9][0-9]{0,2}([.'’ \u00A0\u202F\u2009])[0-9]{3}(?:\1[0-9]{3})*|[0-9]*)(?:,[0-9]+)?-?$", RegexOptions.CultureInvariant)]
    private static partial Regex German();

    [GeneratedRegex(@"^(?=.*[0-9])(?:[+\-\u2212\u2013](?!.*-$))?(?:[1-9][0-9]{0,2}([,'’ \u00A0\u202F\u2009])[0-9]{3}(?:\1[0-9]{3})*|[0-9]*)(?:\.[0-9]+)?-?$", RegexOptions.CultureInvariant)]
    private static partial Regex English();
}
