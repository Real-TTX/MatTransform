using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using MatTransform.Engine.Values;

namespace MatTransform.Core.Bench;

/// <summary>What the values of one spelling have in common.</summary>
public enum SpellingKind
{
    Empty,
    Number,
    Date,
    YesNo,
    Error,

    /// <summary>Nothing but digits, and as many of them.</summary>
    Digits,

    /// <summary>The same signs around the numbers: "2,49 €" and "12,90 €".</summary>
    Pattern,
    Text,

    /// <summary>The value itself.</summary>
    Same,
}

/// <summary>
/// How a value is written. 4,800 prices are written in three or four ways, and those are what somebody has to look at. A spelling is a short text: a sign for its kind and what belongs to it.
/// </summary>
public static class Spelling
{
    /// <summary>What <see cref="Write"/> needs.</summary>
    public const int Longest = Pattern + 1;

    /// <summary>The spelling of a text without a number in it.</summary>
    public const string PlainText = "t";

    private const int Pattern = 40;
    private const string Signs = "e#dyxnpt=";

    /// <summary>Writes the spelling without making a text of it: this runs for every cell of a file.</summary>
    /// <returns>How much of <paramref name="into"/> it takes.</returns>
    public static int Write(Value value, Span<char> into)
    {
        var kind = value.IsBlank ? SpellingKind.Empty : value.Kind switch
        {
            ValueKind.Number => SpellingKind.Number,
            ValueKind.Date => SpellingKind.Date,
            ValueKind.YesNo => SpellingKind.YesNo,
            ValueKind.Error => SpellingKind.Error,
            _ => SpellingKind.Pattern,
        };
        into[0] = Signs[(int)kind];
        return kind == SpellingKind.Pattern ? WriteText(value.AsText().AsSpan().Trim(), into) : 1;
    }

    /// <summary>The spelling as a text.</summary>
    public static string Of(Value value)
    {
        Span<char> room = stackalloc char[Longest];
        return new string(room[..Write(value, room)]);
    }

    /// <summary>The spelling of a value that stands for itself.</summary>
    public static string Same(Value value) => value.IsBlank ? "e" : "=" + value.AsText();

    public static SpellingKind KindOf(string spelling)
    {
        ArgumentException.ThrowIfNullOrEmpty(spelling);
        return (SpellingKind)Signs.IndexOf(spelling[0], StringComparison.Ordinal);
    }

    /// <summary>Of how many digits the values are.</summary>
    public static int DigitsOf(string spelling) => int.Parse(spelling.AsSpan(1), CultureInfo.InvariantCulture);

    /// <summary>What names it in an address: nobody wants the text of a file there.</summary>
    public static string IdOf(string spelling) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(spelling)).AsSpan(..4));

    private static int WriteText(ReadOnlySpan<char> text, Span<char> into)
    {
        var (written, digits) = (1, 0);
        foreach (var c in text)
        {
            if (char.IsAsciiDigit(c))
            {
                digits++;
                if (written > 1 && into[written - 1] == '0')
                {
                    continue;
                }
            }

            if (written > Pattern)
            {
                return Plain(into);
            }

            into[written++] = char.IsAsciiDigit(c) ? '0' : c;
        }

        if (digits == 0)
        {
            return Plain(into);
        }

        if (digits < text.Length)
        {
            return written;
        }

        into[0] = Signs[(int)SpellingKind.Digits];
        digits.TryFormat(into[1..], out var length, provider: CultureInfo.InvariantCulture);
        return length + 1;
    }

    private static int Plain(Span<char> into)
    {
        into[0] = Signs[(int)SpellingKind.Text];
        return 1;
    }
}
