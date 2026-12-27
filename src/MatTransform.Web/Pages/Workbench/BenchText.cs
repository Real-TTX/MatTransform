using System.Globalization;
using System.Net;
using MatTransform.Core.Bench;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;
using MatTransform.Web.Infrastructure;
using MatUi.Razor;
using Microsoft.AspNetCore.Html;

namespace MatTransform.Web.Pages.Workbench;

/// <summary>The words of the workbench.</summary>
public static class BenchText
{
    private const int ShortValue = 60;

    private static string Language => PageTexts.Language;

    /// <summary>A column with its first value, for a select.</summary>
    public static Choice Choice(BenchColumn column)
    {
        ArgumentNullException.ThrowIfNull(column);
        return new Choice(column.Name, PageTexts.ColumnOf(column.Name), column.Samples.Count == 0 ? null : EngineText.Of(Language, column.Samples[0]));
    }

    /// <summary>What stands below a field in the list: where its value comes from.</summary>
    public static string Source(FieldMark mark)
    {
        ArgumentNullException.ThrowIfNull(mark);
        return mark switch
        {
            { IsColumnGone: true } => PageTexts.Get("Bench.ColumnGone", mark.Column),
            { Column: { } column } => "← " + PageTexts.ColumnOf(column),
            { IsFilled: true } => PageTexts.Get("Bench.Fixed"),
            { Row.Field.Required: true } => PageTexts.Get("Bench.Missing"),
            _ => PageTexts.Get("Bench.StaysEmpty"),
        };
    }

    public static (string Icon, string Look, string Text) Status(FieldStatus status) => status switch
    {
        FieldStatus.Error => ("x-circle", "is-error", PageTexts.Get("Bench.Status.Error")),
        FieldStatus.Hint => ("alert", "is-hint", PageTexts.Get("Bench.Status.Hint")),
        FieldStatus.Good => ("check-circle", "is-good", PageTexts.Get("Bench.Status.Good")),
        _ => ("circle", "is-empty", PageTexts.Get("Bench.Status.Empty")),
    };

    /// <summary>The name of a field in a select, with what is wrong with it.</summary>
    public static string Option(FieldMark mark)
    {
        ArgumentNullException.ThrowIfNull(mark);
        return mark.Status is FieldStatus.Error or FieldStatus.Hint ? $"{mark.Row.Field.Name} – {Status(mark.Status).Text}" : mark.Row.Field.Name;
    }

    /// <summary>Like "38 rows: "on request" is not a number".</summary>
    public static string Finding(CountedFinding finding)
    {
        ArgumentNullException.ThrowIfNull(finding);
        var problem = EngineText.Of(Language, new Problem(finding.Code, finding.Values.Count == 0 ? null : finding.Values[0].Text, finding.Limit));
        var others = string.Join(", ", finding.Values.Skip(1).Take(3).Select(value => PageTexts.Get("Value.Text", CleanText.Cut(value.Text, ShortValue))));
        var more = finding.HasMore || finding.Values.Count > 4 ? " …" : "";
        return PageTexts.Get(others.Length == 0 ? "Bench.Finding" : "Bench.Finding.Also", PageTexts.CountOf(finding.Rows, "Deliveries.Rows"), problem, others + more);
    }

    public static string Advice(CountedFinding finding)
    {
        ArgumentNullException.ThrowIfNull(finding);
        return EngineText.Advice(Language, new Problem(finding.Code, null, finding.Limit));
    }

    /// <summary>The name of a spelling: the value itself, how many digits there are, or an example.</summary>
    public static IHtmlContent Name(Chip chip)
    {
        ArgumentNullException.ThrowIfNull(chip);
        return chip.Kind switch
        {
            SpellingKind.Empty => Plain(PageTexts.Get("Value.Empty")),
            SpellingKind.Digits when chip.Digits > 1 => Plain(PageTexts.Get("Bench.Digits", chip.Digits)),
            SpellingKind.Text => Plain(PageTexts.Get("Bench.PlainText")),
            SpellingKind.Date => Plain(PageTexts.Get("Bench.Dates")),
            SpellingKind.Number => Plain(PageTexts.Get("Bench.Numbers")),
            _ => Of(chip.First),
        };
    }

    /// <summary>A value from the file, not longer than a line.</summary>
    public static IHtmlContent Of(Value value) =>
        StepLook.Of(new Outcome(value.Kind == ValueKind.Text && value.AsText().Length > ShortValue ? Value.Of(CleanText.Cut(value.AsText(), ShortValue)) : value));

    /// <summary>What goes out in the field: a price always has two places.</summary>
    public static IHtmlContent Final(Outcome outcome, FieldType type) =>
        type == FieldType.Money && outcome is { Value.Kind: ValueKind.Number, Problem: null } ? Plain(outcome.Value.Number.ToString("N2", CultureInfo.CurrentCulture)) : StepLook.Of(outcome);

    /// <summary>A step as it stands in the chain. A saved rule is called by its name.</summary>
    public static string Line(Step step, IReadOnlyDictionary<string, RuleName> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return step switch
        {
            SavedSteps saved when rules.TryGetValue(saved.Name, out var rule) => rule.Name,
            AppendColumn append => PageTexts.Get("Step.AppendColumn.Line", PageTexts.ColumnOf(append.Column)),
            WhenEmptyColumn other => PageTexts.Get("Step.WhenEmptyColumn.Line", PageTexts.ColumnOf(other.Column)),
            _ => EngineText.Line(Language, step),
        };
    }

    private static HtmlString Plain(string text) => new(WebUtility.HtmlEncode(text));
}
