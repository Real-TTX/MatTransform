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

    /// <summary>
    /// Adds a rule. Cells are filled first, so that every other rule finds them filled. Rows are left out before anybody looks for duplicates: otherwise the last one of an article could throw
    /// out the others and then go itself. Whatever else is new comes last.
    /// </summary>
    /// <param name="meant">What a saved rule stands for; nothing when none can be there.</param>
    public static IReadOnlyList<RowRule> Add(IReadOnlyList<RowRule> rules, RowRule rule, out int at, Func<RowRule, RowRule?>? meant = null)
    {
        ArgumentNullException.ThrowIfNull(rules);
        List<RowRule> after = [.. rules];
        at = (meant?.Invoke(rule) ?? rule) switch
        {
            FillFromAbove => 0,
            DropWhen or KeepWhen when after.FindIndex(one => (meant?.Invoke(one) ?? one) is DropRepeated) is var repeated and >= 0 => repeated,
            _ => after.Count,
        };
        after.Insert(at, rule);
        return after;
    }
}
