using MatTransform.Core.Documents;
using MatTransform.Core.Rules;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;

namespace MatTransform.Core.Profiles;

/// <summary>What becomes of a column that is missing. The names are stored.</summary>
public enum AnswerKind
{
    /// <summary>It is called something else from now on. The profile learns it as soon as the files have gone out.</summary>
    Always,

    /// <summary>It is called something else in this file.</summary>
    Once,

    /// <summary>What it was good for stays empty in this file, and rules that need it do not run.</summary>
    Empty,
}

/// <param name="Column">The one that is missing.</param>
/// <param name="NewColumn">The one that takes its place; nothing for <see cref="AnswerKind.Empty"/>.</param>
/// <param name="By">Who has said so. Whether that person may change profiles is asked once more when the profile learns it.</param>
/// <param name="ByName">The name the person had then.</param>
public sealed record ColumnAnswer(string Column, AnswerKind Kind, string? NewColumn = null, long? By = null, string? ByName = null);

/// <summary>Puts the answers into a profile.</summary>
public static class ColumnAnswers
{
    /// <summary>The answers that also count for the next version of the profile: it needs the column for nothing that nobody has thought of when the question was answered.</summary>
    public static IReadOnlyList<ColumnAnswer> For(ProfileContent before, ProfileContent after, IReadOnlyList<ColumnAnswer> answers, IReadOnlyDictionary<string, RuleContent> rules)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        ArgumentNullException.ThrowIfNull(answers);
        ArgumentNullException.ThrowIfNull(rules);
        return EngineJson.Write(before.Profile.Reading) != EngineJson.Write(after.Profile.Reading) ? [] // it may have other columns by now
            : [.. answers.Where(answer => ColumnUse.For(after.Profile, answer.Column, rules) is { Count: > 0 } now && now.IsSubsetOf(ColumnUse.For(before.Profile, answer.Column, rules)))];
    }

    /// <summary>The profile with the new names. Nothing else changes, and every rule keeps its place: what was found is named by it.</summary>
    /// <param name="rules">The saved rules by their key. One that speaks of a missing column is written out, because other suppliers use it too.</param>
    public static ProfileContent Apply(ProfileContent content, IReadOnlyList<ColumnAnswer> answers, IReadOnlyDictionary<string, RuleContent> rules)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(answers);
        ArgumentNullException.ThrowIfNull(rules);
        if (answers.Count == 0)
        {
            return content;
        }

        var names = answers.ToDictionary(answer => answer.Column, answer => answer.NewColumn, StringComparer.OrdinalIgnoreCase);
        var profile = content.Profile;
        return content with
        {
            Profile = profile with
            {
                Fields = [.. profile.Fields.Select(Field)],
                RowRules = [.. profile.RowRules.Select(Rule)],
            },
        };

        FieldMapping Field(FieldMapping mapping) => mapping with { Column = mapping.Column is { } column && names.TryGetValue(column, out var other) ? other : mapping.Column, Steps = [.. mapping.Steps.SelectMany(step => Steps(step, []))] };

        IEnumerable<Step> Steps(Step step, IReadOnlyList<string> callers) => step switch
        {
            AppendColumn append when names.TryGetValue(append.Column, out var other) => [other is null ? append with { Off = true } : append with { Column = other }],
            WhenEmptyColumn empty when names.TryGetValue(empty.Column, out var other) => [other is null ? empty with { Off = true } : empty with { Column = other }],
            SavedSteps { Off: false } saved when ColumnUse.Of(saved, rules).Any(names.ContainsKey) => rules[saved.Name].Steps!.Where(inner => !callers.Contains(saved.Name)).SelectMany(inner => Steps(inner, [.. callers, saved.Name])),
            _ => [step],
        };

        RowRule Rule(RowRule rule)
        {
            var meant = rule is SavedRowRule saved ? rules.GetValueOrDefault(saved.Name)?.Row : rule;
            var missing = meant?.Names().Where(names.ContainsKey).ToList() ?? [];
            return missing.Count == 0 ? rule
                : missing.Exists(name => names[name] is null) ? rule with { Off = true }
                : meant!.Renamed(name => names.GetValueOrDefault(name) ?? name) with { Off = rule.Off || meant!.Off, Title = rule.Title };
        }
    }
}

/// <summary>Who needs a column.</summary>
internal static class ColumnUse
{
    /// <summary>The columns that a step speaks of, also deep inside a saved one.</summary>
    public static IEnumerable<string> Of(Step step, IReadOnlyDictionary<string, RuleContent> rules, params IReadOnlyList<string> callers) => step switch
    {
        { Off: true } => [],
        AppendColumn append => [append.Column],
        WhenEmptyColumn empty => [empty.Column],
        SavedSteps saved when !callers.Contains(saved.Name) => (rules.GetValueOrDefault(saved.Name)?.Steps ?? []).SelectMany(inner => Of(inner, rules, [.. callers, saved.Name])),
        _ => [],
    };

    /// <summary>What a profile needs a column for, each use with a name of its own.</summary>
    public static HashSet<string> For(Profile profile, string column, IReadOnlyDictionary<string, RuleContent> rules)
    {
        return [.. profile.Fields.Where(mapping => Is(mapping.Column)).Select(mapping => "field " + mapping.FieldId)
            .Concat(profile.Fields.Where(mapping => mapping.Steps.Any(step => Of(step, rules).Any(Is))).Select(mapping => "step " + mapping.FieldId))
            .Concat(RulesOf(profile, rules).Where(rule => rule.Names().Any(Is)).Select(rule => "rule " + EngineJson.HashOf(rule)))];

        bool Is(string? name) => string.Equals(name, column, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>All columns that a profile speaks of.</summary>
    public static HashSet<string> Of(Profile profile, IReadOnlyDictionary<string, RuleContent> rules) =>
        [.. profile.Fields.Select(mapping => mapping.Column).OfType<string>()
            .Concat(profile.Fields.SelectMany(mapping => mapping.Steps).SelectMany(step => Of(step, rules)))
            .Concat(RulesOf(profile, rules).SelectMany(rule => rule.Names()))];

    /// <summary>The rules for the rows of the file that run.</summary>
    public static IEnumerable<RowRule> RulesOf(Profile profile, IReadOnlyDictionary<string, RuleContent> rules) =>
        profile.RowRules.Where(rule => !rule.Off).Select(rule => rule is SavedRowRule saved ? rules.GetValueOrDefault(saved.Name)?.Row : rule).OfType<RowRule>().Where(rule => !rule.Off);
}
