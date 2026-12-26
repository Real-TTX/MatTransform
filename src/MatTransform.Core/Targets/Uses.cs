using MatTransform.Core.Documents;
using MatTransform.Core.Rules;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Writing;

namespace MatTransform.Core.Targets;

/// <summary>Who names something, asked before it is deleted.</summary>
public static class Uses
{
    public static IReadOnlyList<TargetOutput> OutputsOf(string field, IEnumerable<TargetOutput> outputs) => [.. outputs.Where(output => output.Content.AllOtherFields || output.Content.Fields.Contains(field))];

    /// <summary>Outputs that would have no field left.</summary>
    public static IReadOnlyList<TargetOutput> OnlyFieldOf(string field, IEnumerable<TargetOutput> outputs) => [.. outputs.Where(output => !output.Content.AllOtherFields && output.Content.Fields.All(key => key == field))];

    public static IReadOnlyList<SavedRule> RulesOf(string rule, IEnumerable<SavedRule> rules) =>
        [.. rules.Where(other => other.Key != rule && Names(other.Content, rule))];

    /// <summary>The output without a field that is about to go.</summary>
    public static Output Without(this Output output, string field)
    {
        ArgumentNullException.ThrowIfNull(output);
        return output with { Fields = [.. output.Fields.Where(key => key != field)] };
    }

    private static bool Names(RuleContent content, string rule) => content.Steps?.Any(step => step is SavedSteps saved && saved.Name == rule) is true || content.Row is SavedRowRule row && row.Name == rule;
}
