using MatTransform.Core.Documents;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;

namespace MatTransform.Core.Rules;

/// <summary>A rule for whole rows that can be added.</summary>
/// <param name="Rule">How it begins.</param>
/// <param name="Only">The one place where it works; nothing when it works in both.</param>
public sealed record RowOffer(RowRule Rule, RuleStage? Only = null)
{
    public string Key => Rule.GetType().Name;

    public string Name(string language) => EngineText.Kind(language, Rule);

    /// <summary>What it is good for.</summary>
    public string Text(string language) => TextCatalog.Get(language, $"RowRule.{Key}.Text");
}

/// <summary>The rules for whole rows that can be added, and where a new one belongs.</summary>
public static class RowCatalog
{
    private static readonly RowOffer[] Offers =
    [
        new(new DropWhen(new Condition("", Comparison.IsEmpty))),
        new(new KeepWhen(new Condition("", Comparison.IsNotEmpty))),
        new(new FillFromAbove(""), RuleStage.Rows),
        new(new DropRepeated("", Occurrence.Last)),
        new(new SortTiers([]), RuleStage.Result),
        new(new ReportWhen(new Condition("", Comparison.IsEmpty))),
        new(new ReportHigher([], "")),
        new(new SavedRowRule("")),
    ];

    /// <param name="inFile">For a profile. A saved rule cannot name another one.</param>
    public static IReadOnlyList<RowOffer> For(RuleStage stage, bool inFile = false) => [.. Offers.Where(offer => (offer.Only ?? stage) == stage && (inFile || offer.Rule is not SavedRowRule))];

    public static RowOffer? Find(string? key, RuleStage stage, bool inFile = false) => For(stage, inFile).FirstOrDefault(offer => offer.Key == key);

    /// <summary>The price tiers of a target: each price with the quantity in front of it.</summary>
    public static IReadOnlyList<Tier> TiersOf(FieldList fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        var there = fields.Rows.Where(row => row.Group == FieldGroup.Tiers).Select(row => row.Field).ToList();
        return [.. there.Zip(there.Skip(1)).Where(pair => pair.First.Type is FieldType.WholeNumber or FieldType.Number && pair.Second.Type == FieldType.Money).Select(pair => new Tier(pair.First.Id, pair.Second.Id))];
    }

    /// <summary>The offer that a rule was made from.</summary>
    /// <exception cref="NotFoundException">Nobody offers it here.</exception>
    public static RowOffer Of(RowRule rule, RuleStage stage)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return Find(rule.GetType().Name, stage, inFile: true) ?? throw new NotFoundException();
    }

    /// <summary>Adds a rule. Cells are filled first, so that every other rule finds them filled; whatever else is new comes last.</summary>
    public static IReadOnlyList<RowRule> Add(IReadOnlyList<RowRule> rules, RowRule rule, out int at)
    {
        ArgumentNullException.ThrowIfNull(rules);
        at = rule is FillFromAbove ? 0 : rules.Count;
        List<RowRule> after = [.. rules];
        after.Insert(at, rule);
        return after;
    }
}
