using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;

namespace MatTransform.Core.Rules;

/// <summary>What a rule for whole rows is made of: the columns or fields it speaks of, and what it does to a row.</summary>
public static class RuleParts
{
    /// <summary>The columns, or the ids of the fields. None twice.</summary>
    public static IReadOnlyList<string> Names(this RowRule rule) => rule switch
    {
        DropWhen x => [x.Condition.Of],
        KeepWhen x => [x.Condition.Of],
        ReportWhen x => [x.Condition.Of],
        ReportHigher x => [.. x.Of.Append(x.Than).Distinct(StringComparer.OrdinalIgnoreCase)],
        DropRepeated x => [x.Of],
        FillFromAbove x => [x.Column],
        SortTiers x => [.. x.Tiers.SelectMany(tier => new[] { tier.Quantity, tier.Price }).Distinct(StringComparer.Ordinal)],
        _ => [],
    };

    /// <summary>The same rule with other names.</summary>
    public static RowRule Renamed(this RowRule rule, Func<string, string> name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return rule switch
        {
            DropWhen x => x with { Condition = x.Condition with { Of = name(x.Condition.Of) } },
            KeepWhen x => x with { Condition = x.Condition with { Of = name(x.Condition.Of) } },
            ReportWhen x => x with { Condition = x.Condition with { Of = name(x.Condition.Of) } },
            ReportHigher x => x with { Of = [.. x.Of.Select(name)], Than = name(x.Than) },
            DropRepeated x => x with { Of = name(x.Of) },
            FillFromAbove x => x with { Column = name(x.Column) },
            SortTiers x => x with { Tiers = [.. x.Tiers.Select(tier => new Tier(name(tier.Quantity), name(tier.Price)))] },
            _ => rule,
        };
    }

    public static Condition? Condition(this RowRule rule) => rule switch
    {
        DropWhen x => x.Condition,
        KeepWhen x => x.Condition,
        ReportWhen x => x.Condition,
        _ => null,
    };

    /// <summary>The rule can do nothing here, whatever stands in the file: it speaks of nothing, has no value to compare with, or belongs to the other stage.</summary>
    public static bool IsIdle(this RowRule rule, RuleStage stage)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return RowCatalog.Find(rule.GetType().Name, stage) is null || rule.Names().Count == 0 || rule is ReportHigher { Of.Count: 0 }
            || (rule.Condition() is { Comparison: Comparison.IsGreater or Comparison.IsLess or Comparison.Contains or Comparison.StartsWith } condition && string.IsNullOrWhiteSpace(condition.Value));
    }

    /// <summary>What a rule does to the rows it hits.</summary>
    public static RuleEffect Effect(this RowRule rule) => rule switch
    {
        DropWhen or DropRepeated => RuleEffect.Drops,
        KeepWhen => RuleEffect.Keeps,
        ReportWhen or ReportHigher => RuleEffect.Reports,
        _ => RuleEffect.Changes,
    };

    /// <summary>The place in the engine.</summary>
    public static Stage ForEngine(this RuleStage stage) => stage switch
    {
        RuleStage.Rows => Stage.Rows,
        RuleStage.Result => Stage.Result,
        _ => Stage.Field,
    };

    /// <summary>The rule works on whole rows and not on a value.</summary>
    public static bool IsForRows(this RuleStage stage) => stage is RuleStage.Rows or RuleStage.Result;
}

/// <summary>What a rule does to the rows it hits.</summary>
public enum RuleEffect
{
    Drops,

    /// <summary>It leaves out all others.</summary>
    Keeps,
    Changes,
    Reports,
}
