using System.Text.Json.Serialization;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Rules;

/// <summary>A rule for whole rows. Before the fields are filled it speaks of columns, afterwards of the ids of the fields.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "rule")]
[JsonDerivedType(typeof(DropWhen), "dropWhen")]
[JsonDerivedType(typeof(KeepWhen), "keepWhen")]
[JsonDerivedType(typeof(ReportWhen), "reportWhen")]
[JsonDerivedType(typeof(ReportHigher), "reportHigher")]
[JsonDerivedType(typeof(DropRepeated), "dropRepeated")]
[JsonDerivedType(typeof(FillFromAbove), "fillFromAbove")]
[JsonDerivedType(typeof(SortTiers), "sortTiers")]
[JsonDerivedType(typeof(SavedRowRule), "savedRowRule")]
public abstract record RowRule
{
    /// <summary>Switched off, but still there.</summary>
    public bool Off { get; init; }

    /// <summary>What the user calls the rule.</summary>
    public string? Title { get; init; }
}

public sealed record DropWhen(Condition Condition) : RowRule;

/// <summary>Everything else is left out, except rows in which the value cannot be compared.</summary>
public sealed record KeepWhen(Condition Condition) : RowRule;

/// <summary>The row goes out all the same.</summary>
public sealed record ReportWhen(Condition Condition) : RowRule;

/// <summary>Reports rows in which one of the numbers is higher than another one: a price above the recommended one, a tier above the price.</summary>
public sealed record ReportHigher(IReadOnlyList<string> Of, string Than) : RowRule;

public enum Occurrence
{
    First,
    Last,
}

/// <summary>
/// One number, one row. Rows without a number all stay, and so do those with an error in its place. Among the finished rows a row with an error does not count, so a good one with the
/// same number still goes out; among the rows of the file nobody knows yet which row is good.
/// </summary>
public sealed record DropRepeated(string Of, Occurrence Keep) : RowRule;

/// <summary>An empty cell takes the value above it. Only for the rows of the file.</summary>
public sealed record FillFromAbove(string Column) : RowRule
{
    /// <summary>What an empty cell takes below a line with too many cells, where nobody knows which value stands in which column.</summary>
    internal static Value Unknown { get; } = Value.OfError("\u2191?");
}

/// <param name="Quantity">The id of the field with the quantity from which the price is valid.</param>
/// <param name="Price">The id of the field with the price.</param>
public sealed record Tier(string Quantity, string Price);

/// <summary>Brings the tiers of a row into order, the smallest quantity first. Only for the finished rows, and always before a <see cref="DropRepeated"/> that stands right in front.</summary>
public sealed record SortTiers(IReadOnlyList<Tier> Tiers) : RowRule;

/// <summary>A rule from the library.</summary>
public sealed record SavedRowRule(string Name) : RowRule;
