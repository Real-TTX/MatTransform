using MatTransform.Core.Documents;
using MatTransform.Core.Rules;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;

namespace MatTransform.Core.Profiles;

/// <summary>The changes somebody can make to the rules for whole rows, those of the file and those of the result. Like <see cref="ProfileEdit"/> each gives a new profile, and a rule goes by its key (<see cref="StepKeys"/>).</summary>
public static class RuleEdit
{
    public static IReadOnlyList<RowRule> Of(Profile profile, RuleStage stage)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return stage switch
        {
            RuleStage.Rows => profile.RowRules,
            RuleStage.Result => profile.ResultRules,
            _ => throw new NotFoundException(),
        };
    }

    /// <param name="at">The place it got.</param>
    /// <param name="meant">What a saved rule stands for; nothing when none can be there.</param>
    public static ProfileContent Add(ProfileContent content, RuleStage stage, RowRule rule, out int at, Func<RowRule, RowRule?>? meant = null)
    {
        ArgumentNullException.ThrowIfNull(content);
        return With(content, stage, RowCatalog.Add(Of(content.Profile, stage), rule, out at, meant));
    }

    /// <exception cref="ConflictException">There is no such rule any more.</exception>
    public static ProfileContent Change(ProfileContent content, RuleStage stage, string? key, RowRule rule, out int at)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return Replace(content, stage, key, old => rule with { Off = old.Off, Title = old.Title }, out at);
    }

    /// <summary>Switches a rule off, or on again.</summary>
    /// <exception cref="ConflictException">There is no such rule any more.</exception>
    public static ProfileContent Switch(ProfileContent content, RuleStage stage, string? key) => Replace(content, stage, key, old => old with { Off = !old.Off }, out _);

    /// <exception cref="ConflictException">There is no such rule any more.</exception>
    public static ProfileContent Remove(ProfileContent content, RuleStage stage, string? key)
    {
        ArgumentNullException.ThrowIfNull(content);
        var rules = Of(content.Profile, stage);
        var at = StepKeys.Find(rules, key);
        return With(content, stage, [.. rules.Where((_, place) => place != at)]);
    }

    /// <param name="keys">The rules in their new order.</param>
    /// <exception cref="ConflictException">These are not the rules there are.</exception>
    public static ProfileContent Sort(ProfileContent content, RuleStage stage, IReadOnlyList<string> keys)
    {
        ArgumentNullException.ThrowIfNull(content);
        var rules = Of(content.Profile, stage);
        return With(content, stage, [.. StepKeys.Order(rules, keys).Select(place => rules[place])]);
    }

    /// <summary>The rules for the result that also work with another target, now with its fields. A saved one belongs to its target and stays behind.</summary>
    public static IReadOnlyList<RowRule> Carry(IReadOnlyList<RowRule> rules, IReadOnlyList<TargetField> from, IReadOnlyList<TargetField> to)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(from);
        var ids = to.ToDictionary(field => field.TechnicalName, field => field.Id, StringComparer.OrdinalIgnoreCase);
        var next = from.Where(field => ids.ContainsKey(field.TechnicalName)).ToDictionary(field => field.Id, field => ids[field.TechnicalName], StringComparer.Ordinal);
        return [.. rules.Where(rule => rule is not SavedRowRule && rule.Names().All(next.ContainsKey)).Select(rule => rule.Renamed(id => next[id]))];
    }

    private static ProfileContent Replace(ProfileContent content, RuleStage stage, string? key, Func<RowRule, RowRule> change, out int at)
    {
        ArgumentNullException.ThrowIfNull(content);
        var rules = Of(content.Profile, stage);
        var chosen = at = StepKeys.Find(rules, key);
        return With(content, stage, [.. rules.Select((rule, place) => place == chosen ? change(rule) : rule)]);
    }

    private static ProfileContent With(ProfileContent content, RuleStage stage, IReadOnlyList<RowRule> rules) =>
        content with { Profile = stage == RuleStage.Rows ? content.Profile with { RowRules = rules } : content.Profile with { ResultRules = rules } };
}
