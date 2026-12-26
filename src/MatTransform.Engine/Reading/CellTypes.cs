using System.Text;
using System.Text.RegularExpressions;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Reading;

/// <summary>What a cell looks like at first sight.</summary>
internal enum CellType
{
    Blank,

    /// <summary>Text without a digit.</summary>
    Word,

    /// <summary>Text with digits: A1, F-4410, Preis 2.</summary>
    Code,

    /// <summary>10, 2027 or 1.000. May be a value and may be the name of a column.</summary>
    Whole,

    /// <summary>12,50 or 5 €.</summary>
    Amount,

    /// <summary>310 g or 2,5 kg.</summary>
    Measure,

    /// <summary>8 to 14 digits, an EAN for example.</summary>
    LongNumber,
    Date,
    YesNo,
}

internal static partial class CellTypes
{
    /// <summary>What suppliers write where a price is missing, beside a mere dash.</summary>
    private static readonly HashSet<string> InsteadOfPrice = new(StringComparer.OrdinalIgnoreCase)
    {
        "auf Anfrage", "Anfrage", "a. A.", "a.A.", "k. A.", "k.A.", "Tagespreis", "ausverkauft", "on request", "upon request", "POA", "TBA", "n/a", "sold out",
    };

    /// <summary>Stands in the place of a price without being one: "auf Anfrage", a dash.</summary>
    public static bool IsInsteadOfPrice(string text) => InsteadOfPrice.Contains(text.Trim()) || (!string.IsNullOrWhiteSpace(text) && !text.AsSpan().Trim().ContainsAnyExcept("-–—./"));

    /// <summary>4711, KH-12 and BX9 could be article numbers of the same list: digits and no blank.</summary>
    public static bool CouldBeArticle(string text) => !text.Trim().Contains(' ') && Of(Value.Of(text)) is CellType.Code or CellType.Whole or CellType.LongNumber;

    public static bool IsNumber(string text) => IsNumber(Of(Value.Of(text)));

    public static bool IsNumber(CellType type) => type is CellType.Whole or CellType.Amount or CellType.Measure or CellType.LongNumber;

    public static CellType Of(Value value)
    {
        if (value.IsBlank)
        {
            return CellType.Blank;
        }

        switch (value.Kind)
        {
            case ValueKind.Number:
                return !decimal.IsInteger(value.Number) ? CellType.Amount : Math.Abs(value.Number) >= 10_000_000 ? CellType.LongNumber : CellType.Whole;
            case ValueKind.Date:
                return CellType.Date;
            case ValueKind.YesNo:
                return CellType.YesNo;
            case ValueKind.Error:
                return CellType.Amount;
        }

        var text = value.AsText().Trim();
        if (!text.AsSpan().ContainsAnyInRange('0', '9'))
        {
            return CellType.Word;
        }

        if (text.Length > 64)
        {
            return CellType.Code;
        }

        // the number in "0,00 €" or "EUR 12.50"; with any other unit it is a measure
        var bare = NumberInText.Find(text) is { Alone: true, Unclear: false, Word: "" } found && (found.IsMoney || found.Unit.Length == 0) ? found.Number : text;
        switch (NumberReader.Evidence(bare))
        {
            case NumberEvidence.None:
                return Unit().IsMatch(text) && NumberReader.Evidence(NumberReader.WithoutUnit(text)) != NumberEvidence.None ? CellType.Measure
                    : DateReader.Evidence(text) != DateEvidence.None ? CellType.Date
                    : CellType.Code;
            case NumberEvidence.Plain when bare.Length == text.Length:
                return text.Length is >= 8 and <= 14 && text.All(char.IsAsciiDigit) ? CellType.LongNumber : CellType.Whole;
            case NumberEvidence.Either when bare.Length == text.Length:
                return CellType.Whole;
            default:
                return CellType.Amount;
        }
    }

    /// <summary>F-4410 and F-4411 have the same shape, a-0.</summary>
    public static string Shape(string text)
    {
        var shape = new StringBuilder();
        foreach (var c in text.Trim())
        {
            var kind = char.IsAsciiDigit(c) ? '0' : char.IsLetter(c) ? 'a' : char.IsWhiteSpace(c) ? ' ' : c;
            if (shape.Length == 0 || shape[^1] != kind || kind is not ('0' or 'a' or ' '))
            {
                shape.Append(kind);
            }
        }

        return shape.ToString();
    }

    /// <summary>The number comes first: "10 Stk" is an amount, "VK 1" is a name.</summary>
    [GeneratedRegex(@"^[+\-]?[0-9][0-9.,]*\s*[\p{L}%°]{1,5}\.?$", RegexOptions.CultureInvariant)]
    private static partial Regex Unit();
}
