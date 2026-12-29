using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;

namespace MatTransform.Core.Deliveries;

/// <summary>What a rule for whole rows lacks. The names are not stored; each has the sentence <c>RuleLack.&lt;name&gt;</c>.</summary>
public enum RuleFault
{
    ColumnMissing,
    FieldGone,

    /// <summary>The saved rule is not there any more.</summary>
    RuleGone,

    /// <summary>It can do nothing where it stands.</summary>
    Idle,
}

/// <summary>A rule for whole rows that cannot run, so nothing goes out. Somebody has to know which one it is.</summary>
/// <param name="What">The column, the name of the field, or the name of the rule.</param>
public sealed record RuleLack(RuleFault Fault, RulePlace Place, string What = "")
{
    /// <param name="missing">Columns that the file does not have.</param>
    public static IReadOnlyList<RuleLack> Of(RunInput input, IReadOnlyCollection<string> missing)
    {
        ArgumentNullException.ThrowIfNull(input);
        return [.. from stage in new[] { RuleStage.Rows, RuleStage.Result } from one in RuleEdit.Of(input.Profile, stage).Index() where !one.Item.Off from lack in Of(new RulePlace(stage.ForEngine(), one.Index), one.Item) select lack];

        IEnumerable<RuleLack> Of(RulePlace place, RowRule rule) => input.Meant(rule) switch
        {
            null => [new RuleLack(RuleFault.RuleGone, place, input.RuleNames.GetValueOrDefault(((SavedRowRule)rule).Name, ""))],
            { Off: true } => [],
            var meant when place.Stage == Stage.Rows && meant.Names().Where(name => missing.Contains(name, StringComparer.OrdinalIgnoreCase)).ToList() is { Count: > 0 } names => names.Select(name => new RuleLack(RuleFault.ColumnMissing, place, name)),
            var meant when place.Stage == Stage.Result && meant.Names().Where(input.GoneRuleFields.ContainsKey).ToList() is { Count: > 0 } ids => ids.Select(id => new RuleLack(RuleFault.FieldGone, place, input.GoneRuleFields[id])),
            var meant when meant.IsIdle(place.Stage == Stage.Rows ? RuleStage.Rows : RuleStage.Result) => [new RuleLack(RuleFault.Idle, place)],
            _ => [],
        };
    }
}
