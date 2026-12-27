using System.Globalization;

namespace MatTransform.Engine.Values;

public enum ValueKind
{
    Empty,
    Text,
    Number,
    Date,
    YesNo,

    /// <summary>A cell without a value, #N/A or a formula nobody has calculated, or one with too many: a whole object or list. No field takes it.</summary>
    Error,
}

/// <summary>One cell on its way from the source file to the output. It keeps its kind: a date that was read once is never read from text again.</summary>
public readonly struct Value : IEquatable<Value>
{
    private readonly string? _text;
    private readonly decimal _number;
    private readonly DateTime _date;
    private readonly bool _isShown;

    private Value(ValueKind kind, string? text = null, decimal number = 0, DateTime date = default, bool isShown = false)
    {
        Kind = kind;
        _text = text;
        _number = number;
        _date = date;
        _isShown = isShown;
    }

    public static Value Empty => default;

    public ValueKind Kind { get; }

    /// <summary>Nothing in it, or only blanks.</summary>
    public bool IsBlank => Kind == ValueKind.Empty || (Kind == ValueKind.Text && string.IsNullOrWhiteSpace(_text));

    public decimal Number => Kind == ValueKind.Number ? _number : throw new InvalidOperationException($"The value is {Kind}, not a number.");

    public DateTime Date => Kind == ValueKind.Date ? _date : throw new InvalidOperationException($"The value is {Kind}, not a date.");

    /// <summary>The number behind a text the sheet shows, 15.5 behind 15,5%. The text says nothing about how the file writes numbers then. Null for all other values.</summary>
    internal decimal? NumberBehind => _isShown ? _number : null;

    public bool YesNo => Kind == ValueKind.YesNo ? _number != 0 : throw new InvalidOperationException($"The value is {Kind}, not yes or no.");

    public static Value Of(string? text) => string.IsNullOrEmpty(text) ? default : new Value(ValueKind.Text, text);

    public static Value Of(decimal number) => new(ValueKind.Number, number: number);

    public static Value Of(DateTime date) => new(ValueKind.Date, date: DateTime.SpecifyKind(date, DateTimeKind.Unspecified));

    /// <summary>A number that the sheet shows in a way that changes its meaning.</summary>
    internal static Value OfShown(string shown, decimal number) => new(ValueKind.Text, shown, number, isShown: true);

    /// <param name="shown">What the sheet shows, the formula with its equals sign, or the object as it stands in the file.</param>
    public static Value OfError(string shown) => new(ValueKind.Error, shown);

    public static Value Of(bool yes) => new(ValueKind.YesNo, number: yes ? 1 : 0);

    /// <summary>The value as text that is the same on every computer: numbers with a point, dates as 2026-04-05, yes and no as true and false.</summary>
    public string AsText() => Kind switch
    {
        ValueKind.Text or ValueKind.Error => _text!,
        ValueKind.Number => Decimals.ToText(_number),
        ValueKind.Date => _date.ToString(_date.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        ValueKind.YesNo => _number != 0 ? "true" : "false",
        _ => string.Empty,
    };

    /// <summary>What the sheet shows is the same as the same text typed by hand.</summary>
    public bool Equals(Value other) =>
        Kind == other.Kind && (_number == other._number || Kind == ValueKind.Text) && _date == other._date && string.Equals(_text, other._text, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is Value other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Kind, _text, Kind == ValueKind.Text ? 0 : _number, _date);

    public static bool operator ==(Value left, Value right) => left.Equals(right);

    public static bool operator !=(Value left, Value right) => !left.Equals(right);

    public override string ToString() => $"{Kind}: {AsText()}";
}
