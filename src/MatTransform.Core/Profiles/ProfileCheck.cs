using MatTransform.Core.Documents;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;

namespace MatTransform.Core.Profiles;

/// <summary>What a profile speaks of and what is there no longer. Rules go by their keys, because their names went with them.</summary>
public sealed record GoneParts(IReadOnlyList<string> Rules, IReadOnlyList<string> Fields, IReadOnlyList<string> Outputs);

/// <summary>Keeps a profile in a form that can be stored and calculated.</summary>
public static class ProfileCheck
{
    /// <summary>Puts a profile in order. What it does not know stays: it is said aloud and never taken away in silence.</summary>
    /// <exception cref="RuleException">It has become too large.</exception>
    public static ProfileContent Normalise(ProfileContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var profile = content.Profile;
        var after = content with
        {
            Outputs = [.. There(content.Outputs).Distinct()],
            Touched = [.. There(content.Touched).Distinct()],
            Profile = profile with
            {
                Reading = profile.Reading is { HeaderRow: < 0 } reading ? reading with { HeaderRow = null } : profile.Reading ?? ReadOptions.Automatic,
                TimeZone = null, // the one of the installation, whenever something is calculated
                RowRules = There(profile.RowRules),
                ResultRules = There(profile.ResultRules),
                SharedSteps = [.. There(profile.SharedSteps).Where(shared => shared.Step is not null).DistinctBy(shared => shared.Id)],
                Fields = [.. There(profile.Fields).Reverse().DistinctBy(field => field.FieldId).Reverse().Select(field => field with { Steps = There(field.Steps), WithoutShared = There(field.WithoutShared) })],
            },
        };
        Demand(after.Profile);
        Typed.Demand(after);
        return after;
    }

    public static GoneParts Gone(ProfileContent content, IReadOnlyList<TargetField> fields, IReadOnlyCollection<string> rules, IReadOnlyCollection<string> outputs)
    {
        ArgumentNullException.ThrowIfNull(content);
        var ids = fields.Select(field => field.Id).ToHashSet(StringComparer.Ordinal);
        return new GoneParts([.. RulesOf(content.Profile).Except(rules)], [.. content.Profile.Fields.Select(field => field.FieldId).Where(id => !ids.Contains(id))], [.. content.Outputs.Except(outputs)]);
    }

    /// <summary>The keys of the saved rules a profile names.</summary>
    public static IReadOnlyList<string> RulesOf(Profile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var steps = profile.Fields.SelectMany(field => field.Steps).Concat(profile.SharedSteps.Select(shared => shared.Step)).OfType<SavedSteps>().Select(step => step.Name);
        return [.. steps.Concat(profile.RowRules.Concat(profile.ResultRules).OfType<SavedRowRule>().Select(rule => rule.Name)).Distinct()];
    }

    private static void Demand(Profile profile)
    {
        if (profile.SharedSteps.Count + profile.Fields.Sum(field => field.Steps.Count) > Limits.StepsOfAProfile)
        {
            throw new RuleException("Rule.TooManySteps", null, Limits.StepsOfAProfile);
        }

        if (profile.RowRules.Count + profile.ResultRules.Count > Limits.RulesOfAProfile)
        {
            throw new RuleException("Rule.TooManyRules", null, Limits.RulesOfAProfile);
        }
    }

    /// <summary>A stored text may hold nothing in a list where the engine wants something.</summary>
    private static IReadOnlyList<T> There<T>(IReadOnlyList<T>? list)
        where T : class => list is null ? [] : list.Contains(null!) ? [.. list.Where(one => one is not null)] : list;
}
