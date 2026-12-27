using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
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

    /// <summary>
    /// The first output that a changed field stops: "brand" and "brand+" are two names, but XML makes the same element of both. One that did not work before is not its fault.
    /// </summary>
    public static TargetOutput? BrokenBy(string field, IEnumerable<TargetOutput> outputs, FieldList before, FieldList after, string language)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var (old, now) = (before.ForEngine(), after.ForEngine());
        return OutputsOf(field, outputs).FirstOrDefault(output => !OutputTrial.Works(output.Content, now, language) && OutputTrial.Works(output.Content, old, language));
    }

    public static IReadOnlyList<SavedRule> RulesOf(string rule, IEnumerable<SavedRule> rules) =>
        [.. rules.Where(other => other.Key != rule && Names(other.Content, rule))];

    /// <summary>The profiles that use the target.</summary>
    public static IReadOnlyList<ProfileDraft> DraftsOf(Target target, IEnumerable<ProfileDraft> drafts) => [.. drafts.Where(draft => draft.Content.Target == target.Key)];

    public static IReadOnlyList<ProfileDraft> DraftsOf(TargetOutput output, IEnumerable<ProfileDraft> drafts) => [.. drafts.Where(draft => draft.Content.Outputs.Contains(output.Key))];

    /// <summary>The profiles that fill the field.</summary>
    public static IReadOnlyList<ProfileDraft> DraftsOf(Target target, string field, IEnumerable<ProfileDraft> drafts) => [.. DraftsOf(target, drafts).Where(draft => ProfileEdit.IsFilled(ProfileEdit.Of(draft.Content, field)))];

    public static IReadOnlyList<ProfileDraft> DraftsOf(SavedRule rule, IEnumerable<ProfileDraft> drafts) => [.. drafts.Where(draft => ProfileCheck.RulesOf(draft.Content.Profile).Contains(rule.Key))];

    /// <summary>The output without a field that is about to go.</summary>
    public static Output Without(this Output output, string field)
    {
        ArgumentNullException.ThrowIfNull(output);
        return output with { Fields = [.. output.Fields.Where(key => key != field)] };
    }

    private static bool Names(RuleContent content, string rule) => content.Steps?.Any(step => step is SavedSteps saved && saved.Name == rule) is true || content.Row is SavedRowRule row && row.Name == rule;
}
