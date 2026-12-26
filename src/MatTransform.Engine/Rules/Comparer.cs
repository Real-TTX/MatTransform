using MatTransform.Engine.Values;

namespace MatTransform.Engine.Rules;

/// <summary>A number in a cell and how it is written there.</summary>
internal readonly record struct Amount(decimal Number, NumberInText Text);

/// <summary>Compares values from the file with what the user has typed, and with each other. One place for all, so that a condition and a step never disagree.</summary>
internal static class Comparer
{
    /// <summary>
    /// The same value, however it is written: 0,00 is 0, 1.2.27 is 01.02.2027, and capital letters are small ones. A code stays a code: 00042 is not 42, 100.1 is not 100.10,
    /// and 10 m is not 10 kg. A text with two meanings has to be the same in both. Null when 10 was typed and 10 m stands there: nobody knows whether that was meant.
    /// </summary>
    /// <param name="style">How the column of the value writes numbers and dates.</param>
    /// <param name="zone">Where the user is, for times with a zone of their own.</param>
    /// <param name="typed">The value itself was typed in too.</param>
    public static bool? IsSame(Value value, string with, ColumnStyle style, TimeZoneInfo? zone, bool typed = false)
    {
        var text = value.AsText().Trim();
        with = with.Trim();
        if (string.Equals(text, with, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (text.Length == 0 || with.Length == 0)
        {
            return false;
        }

        if (value.Kind == ValueKind.YesNo)
        {
            return YesNoReader.Read(Value.Of(with), NumberStyle.German) is { Problem: null, Value.IsBlank: false } other && other.Value == value;
        }

        if (typed)
        {
            return IsSameIn(null);
        }

        var answers = style.Readings(value).Select(IsSameIn).Distinct().ToList();
        return answers.Count == 1 ? answers[0] : false;

        bool? IsSameIn(ColumnStyle? reading)
        {
            if (AmountOf(value, reading) is not { } left || AmountOf(Value.Of(with), style: null) is not { } right)
            {
                return DateReader.Evidence(with) != DateEvidence.None && OrderOfDays(value, with, reading, zone) == 0;
            }

            var isNumber = value.Kind == ValueKind.Number;
            return left.Number == right.Number && IsWrittenAlike(left.Text, right.Text, isText: !isNumber && !style.ForNumbers) ? HasSameUnit(left, right, isNumber) : false;
        }
    }

    /// <summary>
    /// Below zero when the value is smaller or earlier, null when the two cannot be compared. A unit only matters when both have one: 310 g is more than 300, but nobody knows
    /// whether it is more than 30 kg.
    /// </summary>
    public static int? Order(Value value, string with, ColumnStyle style, TimeZoneInfo? zone)
    {
        with = with.Trim();
        return AmountOf(value, style) is { } left && AmountOf(Value.Of(with), style: null) is { } right
            ? left.Text.FitsUnitOf(right.Text) ? left.Number.CompareTo(right.Number) : null
            : OrderOfDays(value, with, style, zone);
    }

    /// <summary>The number in a cell or a field, with or without a unit. Null when there is none, or something else beside it.</summary>
    /// <param name="style">Null for what the user has typed.</param>
    public static Amount? AmountOf(Value value, ColumnStyle? style)
    {
        if (value.Kind == ValueKind.Number)
        {
            return new Amount(value.Number, new NumberInText(value.AsText()));
        }

        if (value.Kind != ValueKind.Text || NumberInText.Find(value.AsText()) is not { Alone: true, Unclear: false } found)
        {
            return null;
        }

        if (value.NumberBehind is { } behind)
        {
            return new Amount(behind, found);
        }

        var read = style is null ? NumberReader.ReadTyped(found.Number) : NumberReader.Read(found.Number, style.Numbers);
        return read.Problem is null ? new Amount(read.Value.Number, found) : null;
    }

    /// <summary>Two texts with the same number may still be two codes.</summary>
    private static bool IsWrittenAlike(NumberInText value, NumberInText with, bool isText)
    {
        var codes = IsCode(value.Number) || IsCode(with.Number) || (isText && !value.IsMoney && !with.IsMoney && HasOtherPlaces(value.Number, with.Number));
        return !codes && string.Equals(value.Word, with.Word, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A price needs no currency to be the same, 19 is 19 %, and nothing of anything is 0. Any other unit that was not typed is an open question.</summary>
    private static bool? HasSameUnit(Amount value, Amount with, bool isNumber)
    {
        var (text, typed) = (value.Text, with.Text);
        var unit = text.Unit.Length > 0 ? text : typed;
        if (text.Unit == typed.Unit || (text.FitsUnitOf(typed) && (isNumber || value.Number == 0 || unit.IsMoney || unit.Unit == "%")))
        {
            return true;
        }

        return typed.Unit.Length == 0 ? null : false;
    }

    /// <summary>00042 and 01.1, but not 0,50.</summary>
    private static bool IsCode(string number) => number.Length > 1 && number[0] == '0' && char.IsAsciiDigit(number[1]);

    /// <summary>1.1 and 1.10. With another sign, 1,1 and 1.10, somebody has only typed it his own way.</summary>
    private static bool HasOtherPlaces(string number, string with)
    {
        var (sign, other) = (number.LastIndexOfAny(['.', ',']), with.LastIndexOfAny(['.', ',']));
        return sign >= 0 && other >= 0 && number[sign] == with[other] && number.Length - sign != with.Length - other;
    }

    /// <summary>A day typed without a time means the whole day.</summary>
    private static int? OrderOfDays(Value value, string with, ColumnStyle? style, TimeZoneInfo? zone)
    {
        var dayOnly = !with.Contains(':', StringComparison.Ordinal);
        return DateReader.Read(value, style?.Dates ?? DateStyle.DayFirst, zone, dayOnly, out _) is { Problem: null, Value.Kind: ValueKind.Date } left
            && DateReader.Read(Value.Of(with), DateStyle.DayFirst, zone: null, dayOnly, out _) is { Problem: null, Value.Kind: ValueKind.Date } right
            ? left.Value.Date.CompareTo(right.Value.Date)
            : null;
    }
}
