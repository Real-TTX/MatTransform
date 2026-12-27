using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;

namespace MatTransform.Core.Rules;

/// <summary>The form of a rule for whole rows, as it was typed. Every kind uses some of the fields.</summary>
public sealed record RowRuleInput
{
    /// <summary>The name of the kind: DropWhen.</summary>
    public string? Kind { get; init; }

    /// <summary>The column or the id of the field.</summary>
    public string? Of { get; init; }
    public Comparison Comparison { get; init; }
    public string? Value { get; init; }
    public Occurrence Keep { get; init; } = Occurrence.Last;

    /// <summary>What the others must not be higher than.</summary>
    public string? Than { get; init; }

    /// <summary>The key of a saved rule.</summary>
    public string? Rule { get; init; }

    /// <summary>Those that must not be higher; or the quantities of the tiers, and in the same place of <see cref="To"/> their prices.</summary>
    public IReadOnlyList<string?> From { get; init; } = [];
    public IReadOnlyList<string?> To { get; init; } = [];

    /// <summary>Fills the form.</summary>
    /// <param name="typeOf">The type of a field; nothing for a column.</param>
    public static RowRuleInput Fill(string language, RowRule rule, Func<string, FieldType?> typeOf)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(typeOf);
        var form = new RowRuleInput { Kind = rule.GetType().Name, Of = rule.Names().FirstOrDefault() };
        return rule switch
        {
            _ when rule.Condition() is { } condition => form with { Comparison = condition.Comparison, Value = ConditionValue.Show(condition, typeOf(condition.Of), language) },
            DropRepeated x => form with { Keep = x.Keep },
            ReportHigher x => form with { From = x.Of, Than = x.Than },
            SortTiers x => form with { From = [.. x.Tiers.Select(tier => tier.Quantity)], To = [.. x.Tiers.Select(tier => tier.Price)] },
            SavedRowRule x => form with { Rule = x.Name },
            _ => form,
        };
    }

    /// <summary>Makes the rule.</summary>
    /// <param name="language">The one in which numbers were typed.</param>
    /// <param name="typeOf">The type of a field; nothing for a column.</param>
    /// <exception cref="RuleException">Something is missing or does not fit.</exception>
    /// <exception cref="NotFoundException">There is no such kind of rule here.</exception>
    public RowRule Read(RuleStage stage, string language, Func<string, FieldType?> typeOf)
    {
        var missing = stage == RuleStage.Rows ? "Rule.ColumnMissing" : "Rule.FieldMissing";
        return RowCatalog.Find(Kind, stage, inFile: true)?.Rule switch
        {
            DropWhen => new DropWhen(ReadCondition()),
            KeepWhen => new KeepWhen(ReadCondition()),
            ReportWhen => new ReportWhen(ReadCondition()),
            DropRepeated => new DropRepeated(Chosen(Of, nameof(Of), missing), Keep),
            FillFromAbove => new FillFromAbove(Chosen(Of, nameof(Of), missing)),
            ReportHigher => ReadHigher(),
            SortTiers => new SortTiers(ReadTiers()),
            SavedRowRule => new SavedRowRule(Chosen(Rule, nameof(Rule), "Rule.WhichRule")),
            _ => throw new NotFoundException(),
        };

        Condition ReadCondition()
        {
            var of = Chosen(Of, nameof(Of), missing);
            if (Comparison is Comparison.IsEmpty or Comparison.IsNotEmpty)
            {
                return new Condition(of, Comparison);
            }

            var value = Typed.Line(Value, Limits.Text, nameof(Value)) ?? throw new RuleException("Rule.ValueMissing", nameof(Value)) { OnlyMissing = true };
            return Comparison is Comparison.IsGreater or Comparison.IsLess && !value.Any(char.IsAsciiDigit)
                ? throw new RuleException("Rule.NotANumber", nameof(Value), value)
                : ConditionValue.Store(new Condition(of, Comparison, value), typeOf(of), language);
        }

        ReportHigher ReadHigher()
        {
            var than = Chosen(Than, nameof(Than), missing);
            var of = From.OfType<string>().Where(one => one.Length is > 0 and <= Limits.ColumnName && one != than).Distinct(StringComparer.Ordinal).ToList();
            return of.Count == 0 ? throw new RuleException(stage == RuleStage.Rows ? "Rule.NoColumns" : "Rule.NoFields", nameof(From)) { OnlyMissing = true } : new ReportHigher(of, than);
        }
    }

    /// <summary>A line without anything is one that nobody has filled in.</summary>
    private IReadOnlyList<Tier> ReadTiers()
    {
        var tiers = From.Select((from, place) => (Quantity: from ?? "", Price: To.ElementAtOrDefault(place) ?? "")).Where(tier => tier != ("", "")).ToList();
        return tiers.Exists(tier => tier.Quantity.Length == 0 || tier.Price.Length == 0) ? throw new RuleException("Rule.TierHalf", nameof(From)) { OnlyMissing = true }
            : tiers.Count < 2 ? throw new RuleException("Rule.TiersMissing", nameof(From)) { OnlyMissing = true }
            : tiers.SelectMany(tier => new[] { tier.Quantity, tier.Price }).Distinct().Count() < tiers.Count * 2 ? throw new RuleException("Rule.TierTwice", nameof(From))
            : [.. tiers.Select(tier => new Tier(tier.Quantity, tier.Price))];
    }

    private static string Chosen(string? key, string field, string missing) =>
        string.IsNullOrEmpty(key) ? throw new RuleException(missing, field) { OnlyMissing = true } : key.Length <= Limits.ColumnName ? key : throw new RuleException("Rule.TooLong", field, Limits.ColumnName);
}
