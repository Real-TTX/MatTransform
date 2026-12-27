using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Rules;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;

namespace MatTransform.Core.Profiles;

/// <summary>A column that the profile needs and the file does not have.</summary>
/// <param name="Column">What it was called.</param>
/// <param name="Fields">The names of the fields that come from it.</param>
/// <param name="CanStayEmpty">Without it the articles still go out.</param>
/// <param name="IsForRules">Only rules for rows need it.</param>
/// <param name="Before">What stood in it in the last list; nothing when that is not known.</param>
/// <param name="Candidate">The column that it most likely is now.</param>
public sealed record ColumnQuestion(string Column, IReadOnlyList<string> Fields, bool CanStayEmpty, bool IsForRules, FoundColumn? Before, string? Candidate)
{
    /// <summary>The rules for rows that need it. A saved one stands here as what it does.</summary>
    public IReadOnlyList<RowRule> Rules { get; init; } = [];

    /// <summary>The columns that the profile speaks of and the file does not have, as the engine finds them when it calculates.</summary>
    public static IReadOnlyList<string> Missing(Profile profile, IReadOnlyList<FoundColumn> now, IReadOnlyDictionary<string, RuleContent> rules)
    {
        var there = now.Select(column => column.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. ColumnUse.Of(profile, rules).Where(name => !there.Contains(name)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>One question for every missing column. No column is proposed twice, and none that the profile uses already.</summary>
    /// <param name="content">The profile without the answers.</param>
    /// <param name="now">The columns of this file.</param>
    /// <param name="before">Those of the last one that went out.</param>
    /// <param name="earlier">What the column of a field was called in the versions before, the newest first.</param>
    public static IReadOnlyList<ColumnQuestion> Of(ProfileContent content, IReadOnlyList<string> missing, IReadOnlyList<FoundColumn> now, IReadOnlyList<FoundColumn> before, FieldList fields, WordList words, IReadOnlyDictionary<string, RuleContent> rules, IReadOnlyList<FieldMapping>? earlier = null)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(missing);
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(words);
        var used = ColumnUse.Of(content.Profile, rules).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var free = now.Select(column => column.Name).Where(name => !used.Contains(name) && MadeUpName.Of(name) is null).ToList();
        var questions = new List<ColumnQuestion>();
        foreach (var column in missing)
        {
            var mapped = content.Profile.Fields.Where(mapping => Is(mapping.Column)).ToList();
            var ids = content.Profile.Fields.Where(mapping => Is(mapping.Column) || mapping.Steps.Any(step => ColumnUse.Of(step, rules).Any(Is))).Select(mapping => mapping.FieldId).ToList();
            var needing = fields.Rows.Where(row => ids.Contains(row.Field.Id)).ToList();
            var isNeeded = needing.Exists(row => row.Field.Required && mapped.Exists(mapping => mapping.FieldId == row.Field.Id && !mapping.Steps.Any(step => !step.Off && step is WhenEmpty or FixedValue)));
            var old = (earlier ?? []).Where(mapping => mapped.Exists(now => now.FieldId == mapping.FieldId)).Select(mapping => free.Find(name => string.Equals(name, mapping.Column, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(name => name is not null);
            var candidate = old ?? Closest(column, free, [.. needing.Where(row => mapped.Exists(mapping => mapping.FieldId == row.Field.Id))], words);
            free.Remove(candidate ?? "");
            questions.Add(new ColumnQuestion(column, [.. needing.Select(row => row.Field.Name)], !isNeeded, ids.Count == 0, before.FirstOrDefault(one => Is(one.Name)), candidate)
            {
                Rules = [.. content.Profile.RowRules.Where(rule => !rule.Off).Select(rule => rule is SavedRowRule saved ? rules.GetValueOrDefault(saved.Name)?.Row : rule).OfType<RowRule>().Where(rule => rule.Names().Any(Is))],
            });

            bool Is(string? name) => string.Equals(name, column, StringComparison.OrdinalIgnoreCase);
        }

        return questions;
    }

    /// <summary>First what the dictionary says about the field, then a column that is called like the old one.</summary>
    private static string? Closest(string column, List<string> free, IReadOnlyList<FieldRow> rows, WordList words)
    {
        foreach (var row in rows)
        {
            if (FirstMapping.Suggest(free, new FieldList([row]), new WordList([.. words.Rows.Where(word => word.Word is null || word.Word.FieldId == row.Field.Id)])) is [var found])
            {
                return found.Column;
            }
        }

        var like = new TargetField("like", column, column, rows.Count > 0 ? rows[0].Field.Type : FieldType.Text);
        return FirstMapping.Suggest(free, new FieldList([new FieldRow(like, FieldGroup.Article)]), WordList.New) is [var same] ? same.Column : null;
    }
}
