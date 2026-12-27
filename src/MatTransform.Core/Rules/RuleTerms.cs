using MatTransform.Core.Documents;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;

namespace MatTransform.Core.Rules;

/// <param name="Type">Nothing for a field that is gone.</param>
public sealed record RuleField(string Name, FieldType? Type);

/// <summary>The words for a rule for whole rows: what its columns, fields and saved rules are called. A finding, a list and a question all get their sentence here.</summary>
/// <param name="Fields">The fields by their id.</param>
/// <param name="Rules">What the saved rules are called, by their key.</param>
/// <param name="ColumnName">What a column without a heading is called.</param>
public sealed record RuleTerms(IReadOnlyDictionary<string, RuleField> Fields, IReadOnlyDictionary<string, string> Rules, Func<string, string> ColumnName)
{
    private const int MostNames = 3;
    private const int LongestValue = 60;

    /// <summary>The fields of a target, also those that are gone.</summary>
    public static IReadOnlyDictionary<string, RuleField> Of(IReadOnlyList<TargetField> fields, IReadOnlyList<GoneField> gone)
    {
        ArgumentNullException.ThrowIfNull(fields);
        var names = fields.ToDictionary(field => field.Id, field => new RuleField(field.Name, field.Type), StringComparer.Ordinal);
        foreach (var field in gone)
        {
            names.TryAdd(field.Id, new RuleField(field.Name, null));
        }

        return names;
    }

    /// <summary>What a column or a field is called.</summary>
    public string NameOf(Stage stage, string of) => stage == Stage.Rows ? ColumnName(of) : Fields.GetValueOrDefault(of) is { Name.Length: > 0 } field ? field.Name : of;

    /// <summary>What the rule is called: "Leave out the row". A saved one has the name that somebody gave it; nothing when it is gone.</summary>
    public string? Title(string language, RowRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return rule is SavedRowRule saved ? Rules.GetValueOrDefault(saved.Name) : TextCatalog.Get(language, $"RowRule.{rule.GetType().Name}.Title");
    }

    /// <summary>What it looks at: "when the price is empty".</summary>
    public string Text(string language, Stage stage, RowRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return rule switch
        {
            SavedRowRule => EngineText.Kind(language, rule),
            DropRepeated x => TextCatalog.Get(language, "RowRule.DropRepeated.Line." + x.Keep, NameOf(stage, x.Of)),
            FillFromAbove x => TextCatalog.Get(language, "RowRule.FillFromAbove.Line", NameOf(stage, x.Column)),
            SortTiers x => TextCatalog.Get(language, x.Tiers.Count == 1 ? "RowRule.SortTiers.Line.One" : "RowRule.SortTiers.Line", x.Tiers.Count),
            ReportHigher x => TextCatalog.Get(language, "RowRule.ReportHigher.Line", Names(language, [.. x.Of.Select(of => NameOf(stage, of))]), NameOf(stage, x.Than)),
            _ when rule.Condition() is { } condition => TextCatalog.Get(language, $"Comparison.{condition.Comparison}.Clause", NameOf(stage, condition.Of), Value(language, stage, condition)),
            _ => "",
        };
    }

    /// <summary>Both in one sentence, for a place where nothing else says which rule it is.</summary>
    public string Sentence(string language, Stage stage, RowRule rule) => rule is SavedRowRule
        ? Title(language, rule) ?? TextCatalog.Get(language, "RowRule.Gone")
        : TextCatalog.Get(language, rule.Condition() is null && rule is not ReportHigher ? "RowRule.Sentence" : "RowRule.Sentence.When", Title(language, rule), Text(language, stage, rule));

    /// <summary>What a rule has found in a row: "The list price is empty".</summary>
    public string Reported(string language, Stage stage, RowRule rule) => rule switch
    {
        ReportWhen { Condition: { } condition } => TextCatalog.Get(language, $"Comparison.{condition.Comparison}.Sentence", NameOf(stage, condition.Of), Value(language, stage, condition)),
        ReportHigher x => TextCatalog.Get(language, "RowRule.ReportHigher.Sentence", Names(language, [.. x.Of.Select(of => NameOf(stage, of))]), NameOf(stage, x.Than)),
        _ => Title(language, rule) ?? "",
    };

    private string Value(string language, Stage stage, Condition condition) =>
        CleanText.Cut(ConditionValue.Show(condition, stage == Stage.Result ? Fields.GetValueOrDefault(condition.Of)?.Type : null, language), LongestValue);

    private static string Names(string language, IReadOnlyList<string> names) => names.Count switch
    {
        1 => names[0],
        <= MostNames => TextCatalog.Get(language, "RowRule.Or", string.Join(", ", names.SkipLast(1)), names[^1]),
        _ => TextCatalog.Get(language, "RowRule.OrMore", string.Join(", ", names.Take(MostNames - 1)), names.Count - MostNames + 1),
    };
}
