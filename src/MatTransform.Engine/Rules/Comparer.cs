using MatTransform.Engine.Values;

namespace MatTransform.Engine.Rules;

/// <summary>Compares values from the file with what the user has typed, and with each other. One place for all, so that a condition and a step never disagree.</summary>
internal static class Comparer
{
    /// <summary>
    /// The same value, however it is written: 0,00 is 0, 1.2.27 is 01.02.2027, and capital letters are small ones. A code stays a code: 00042 is not 42, and 10 m is not 10 kg.
    /// </summary>
    /// <param name="style">How the column of the value writes numbers and dates.</param>
    /// <param name="typed">The value itself was typed in too.</param>
    public static bool IsSame(Value value, string with, ColumnStyle style, bool typed = false)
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

        switch (value.Kind)
        {
            case ValueKind.Number or ValueKind.Date:
                return Order(value, with, style) == 0;

            case ValueKind.YesNo:
                return YesNoReader.Read(Value.Of(with), NumberStyle.German) is { Problem: null, Value.IsBlank: false } other && other.Value == value;

            case ValueKind.Text:
                var number = NumberReader.WithoutCurrency(text);
                var wanted = NumberReader.WithoutCurrency(with);
                if (!IsCode(number) && !IsCode(wanted)
                    && (typed ? Settings.ReadNumber(number) : NumberReader.Read(number, style.Numbers)) is { Problem: null, Value.Kind: ValueKind.Number } left
                    && Settings.ReadNumber(wanted) is { Problem: null, Value.Kind: ValueKind.Number } right)
                {
                    return left.Value.Number == right.Value.Number;
                }

                return DateReader.Evidence(text) != DateEvidence.None && DateReader.Evidence(with) != DateEvidence.None
                    && DateReader.Read(text, typed ? DateStyle.DayFirst : style.Dates) is { Problem: null } day
                    && DateReader.Read(with, DateStyle.DayFirst) is { Problem: null } wantedDay
                    && day.Value == wantedDay.Value;

            default:
                return false;
        }
    }

    /// <summary>Below zero when the value is smaller or earlier, null when the two cannot be compared. A unit does not matter: 310 g is more than 300.</summary>
    public static int? Order(Value value, string with, ColumnStyle style)
    {
        with = with.Trim();
        if (value.IsBlank || with.Length == 0)
        {
            return null;
        }

        if (value.Kind != ValueKind.Date && NumberOf(value, style) is { } number && Settings.ReadNumber(NumberReader.WithoutUnit(with)) is { Problem: null, Value.Kind: ValueKind.Number } limit)
        {
            return number.CompareTo(limit.Value.Number);
        }

        var date = value.Kind switch
        {
            ValueKind.Date => value,
            ValueKind.Text => DateReader.Read(value.AsText(), style.Dates),
            _ => Value.Empty,
        };
        return date is { Problem: null, Value.Kind: ValueKind.Date } && DateReader.Read(with, DateStyle.DayFirst) is { Problem: null } day ? date.Value.Date.CompareTo(day.Value.Date) : null;
    }

    /// <summary>The number in a cell or a field, with or without a unit. Null when there is none.</summary>
    public static decimal? NumberOf(Value value, ColumnStyle style) => value.Kind switch
    {
        ValueKind.Number => value.Number,
        ValueKind.Text => NumberReader.Read(NumberReader.WithoutUnit(value.AsText()), style.Numbers) is { Problem: null, Value.Kind: ValueKind.Number } read ? read.Value.Number : null,
        _ => null,
    };

    private static bool IsCode(string text) => text.Length > 1 && text[0] == '0' && char.IsAsciiDigit(text[1]);
}
