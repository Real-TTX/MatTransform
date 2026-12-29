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
    public static IReadOnlyList<string> ProfilesOf(Target target, IEnumerable<NamedProfile> profiles) => Named(profiles, content => content.Target == target.Key);

    /// <summary>The profiles that make the file, one for each supplier. What is saved comes first, so a draft stands here only when nothing else makes it.</summary>
    public static IReadOnlyList<NamedProfile> ProfilesOf(TargetOutput output, IEnumerable<NamedProfile> profiles)
    {
        ArgumentNullException.ThrowIfNull(output);
        return [.. profiles.Where(one => one.Content.Outputs.Contains(output.Key)).OrderBy(one => one.Profile is null).DistinctBy(one => one.Name).OrderBy(one => one.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>The profiles that fill the field.</summary>
    public static IReadOnlyList<string> ProfilesOf(Target target, string field, IEnumerable<NamedProfile> profiles) => Named(profiles, content => content.Target == target.Key && ProfileEdit.IsFilled(ProfileEdit.Of(content, field)));

    public static IReadOnlyList<string> ProfilesOf(SavedRule rule, IEnumerable<NamedProfile> profiles) => Named(profiles, content => ProfileCheck.RulesOf(content.Profile).Contains(rule.Key));

    /// <summary>The profiles with a rule for the result that needs the field.</summary>
    public static IReadOnlyList<string> RuledBy(Target target, string field, IEnumerable<NamedProfile> profiles) =>
        Named(profiles, content => content.Target == target.Key && content.Profile.ResultRules.Any(rule => rule.Names().Contains(field)));

    /// <summary>The saved rules that need the field.</summary>
    public static IReadOnlyList<string> RuledBy(Target target, string field, IEnumerable<SavedRule> rules) =>
        [.. rules.Where(rule => rule.TargetId == target.Id && rule.Content.Row?.Names().Contains(field) is true).Select(rule => rule.Name)];

    /// <summary>The saved rules that speak of its fields.</summary>
    public static IReadOnlyList<string> RulesOf(Target target, IEnumerable<SavedRule> rules) => [.. rules.Where(rule => rule.TargetId == target.Id).Select(rule => rule.Name)];

    /// <summary>The output without a field that is about to go.</summary>
    public static Output Without(this Output output, string field)
    {
        ArgumentNullException.ThrowIfNull(output);
        return output with { Fields = [.. output.Fields.Where(key => key != field)] };
    }

    /// <summary>The suppliers whose profile does it. A profile and the changes that somebody is making at it are one.</summary>
    private static IReadOnlyList<string> Named(IEnumerable<NamedProfile> profiles, Func<ProfileContent, bool> does) => [.. profiles.Where(one => does(one.Content)).Select(one => one.Name).Distinct()];

    private static bool Names(RuleContent content, string rule) => content.Steps?.Any(step => step is SavedSteps saved && saved.Name == rule) is true || content.Row is SavedRowRule row && row.Name == rule;
}
