using System.Text.Json.Serialization;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Rules;

public enum Comparison
{
    IsEmpty,
    IsNotEmpty,

    /// <summary>The same value, however it is written: 0,00 is 0.</summary>
    Is,
    IsNot,
    Contains,
    StartsWith,
    IsGreater,
    IsLess,
}

/// <param name="Of">The column, or the id of the field.</param>
/// <param name="Value">What it is compared with. Capital and small letters are the same.</param>
public sealed record Condition(string Of, Comparison Comparison, string Value = "")
{
    /// <summary>Greater, less, contains and starts with ask for nothing as long as there is no value. "Is" without one asks for an empty cell.</summary>
    internal bool IsUnfinished => string.IsNullOrWhiteSpace(Value) && Comparison is Comparison.IsGreater or Comparison.IsLess or Comparison.Contains or Comparison.StartsWith;

    /// <summary>What the value is, and not only whether there is one.</summary>
    internal bool AsksForValue => Comparison is not (Comparison.IsEmpty or Comparison.IsNotEmpty);

    /// <summary>A time is read then and compared with a day. "Contains" and "starts with" only look at its text.</summary>
    [JsonIgnore]
    public bool AsksForDay => Comparison is Comparison.Is or Comparison.IsNot or Comparison.IsGreater or Comparison.IsLess && DateReader.Evidence(Value) != DateEvidence.None;

    /// <summary>
    /// Null when nobody can say: "auf Anfrage" is neither greater nor less than 100, 10 m may be the 10 that was typed or not, #N/A may be anything, and 1.450 is less than 5 or
    /// not. An empty cell is neither of them for sure.
    /// </summary>
    internal bool? Holds(Value value, ColumnStyle style, TimeZoneInfo? zone)
    {
        var answers = style.Readings(value).Select(reading => Holds(value, value.AsText().Trim(), Value.Trim(), reading, zone)).Distinct().ToList();
        return answers.Count == 1 ? answers[0] : null;
    }

    private bool? Holds(Value value, string text, string with, ColumnStyle style, TimeZoneInfo? zone)
    {
        switch (Comparison)
        {
            case Comparison.IsEmpty:
                return value.IsBlank;
            case Comparison.IsNotEmpty:
                return !value.IsBlank;
            case Comparison.IsGreater or Comparison.IsLess:
                return value.IsBlank ? false : Comparer.Order(value, with, style, zone) is { } order ? (Comparison == Comparison.IsGreater ? order > 0 : order < 0) : null;
        }

        bool? fits = Comparison switch
        {
            Comparison.Contains => text.Contains(with, StringComparison.OrdinalIgnoreCase),
            Comparison.StartsWith => text.StartsWith(with, StringComparison.OrdinalIgnoreCase),
            _ => Comparer.IsSame(value, with, style, zone),
        };

        // who asks for #N/A finds it, but it says nothing about any other value
        return fits is null || (fits == false && value.Kind == ValueKind.Error) ? null : fits != (Comparison == Comparison.IsNot);
    }
}
