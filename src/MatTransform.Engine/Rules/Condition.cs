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
    /// <summary>Null when nobody can say: "auf Anfrage" is neither greater nor less than 100. An empty cell is neither of them for sure.</summary>
    internal bool? Holds(Value value, ColumnStyle style)
    {
        var text = value.AsText().Trim();
        var with = Value.Trim();
        return Comparison switch
        {
            Comparison.IsEmpty => value.IsBlank,
            Comparison.IsNotEmpty => !value.IsBlank,
            Comparison.Is => Comparer.IsSame(value, with, style),
            Comparison.IsNot => !Comparer.IsSame(value, with, style),
            Comparison.Contains => with.Length > 0 && text.Contains(with, StringComparison.OrdinalIgnoreCase),
            Comparison.StartsWith => with.Length > 0 && text.StartsWith(with, StringComparison.OrdinalIgnoreCase),
            _ when value.IsBlank => false,
            _ when Comparer.Order(value, with, style) is { } order => Comparison == Comparison.IsGreater ? order > 0 : order < 0,
            _ => null,
        };
    }
}
