using System.Net;
using MatTransform.Core.Bench;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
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
    /// <summary>From here on nobody finds a column without searching.</summary>
    public const int ManyColumns = 15;

    private const int ShortValue = 60;
    private const int NamedColumns = 4;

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

    /// <summary>The field comes first, because that is what the person knows: "Net price: 38 times not a number, for example “on request”".</summary>
    /// <param name="field">The name of the field; nothing when the row itself is wrong.</param>
    /// <param name="isFilled">Something is mapped to the field.</param>
    /// <param name="rule">What a rule has found, see <see cref="RowRuleLook.Reported"/>.</param>
    public static string Finding(CountedFinding finding, string? field, bool isFilled = true, string? rule = null)
    {
        ArgumentNullException.ThrowIfNull(finding);
        if (rule is not null)
        {
            return PageTexts.Get("Finding.Field", rule, finding.Code == ProblemCode.Reported ? PageTexts.CountOf(finding.Rows, "Deliveries.Rows") : HowOften(finding));
        }

        if (field is null)
        {
            return PageTexts.Get("Finding.Field", PageTexts.CountOf(finding.Rows, "Deliveries.Rows"), WhatIsWrong(finding));
        }

        return finding switch
        {
            { Code: ProblemCode.Missing } when !isFilled => PageTexts.Get("Finding.Field", field, PageTexts.Get("Bench.Missing")),
            { IsWithoutPrice: true } => PageTexts.Get("Finding.WithoutPrice", PageTexts.CountOf(finding.Rows, "Out.Count"), field),
            { Code: ProblemCode.Missing } => PageTexts.Get("Finding.Field", field, PageTexts.CountOf(finding.Rows, "Finding.Empty")),
            { Code: ProblemCode.SpacesAround } => PageTexts.Get("Finding.Field", field, PageTexts.CountOf(finding.Rows, "Finding.Spaces")),
            { Limit: not null, Values.Count: > 0 } => PageTexts.Get("Finding.Limit", field, WhatIsWrong(finding), PageTexts.CountOf(finding.Rows, "Deliveries.Rows")),
            _ => PageTexts.Get("Finding.Field", field, HowOften(finding)),
        };
    }

    /// <summary>What is wrong, for a row of which nothing more is known.</summary>
    private static string WhatIsWrong(CountedFinding finding) =>
        finding is { Limit: not null, Values.Count: > 0 } ? EngineText.Of(Language, new Problem(finding.Code, finding.Values[0].Text, finding.Limit)) : WithExample(finding, Short(finding));

    /// <summary>"38 times not a number, for example “on request”".</summary>
    private static string HowOften(CountedFinding finding) => finding is { Limit: not null, Values.Count: > 0 }
        ? PageTexts.Get(finding.Rows == 1 ? "Finding.Times.One" : "Finding.Times", UiHtml.Number(finding.Rows), WhatIsWrong(finding))
        : WithExample(finding, PageTexts.Get(finding.Rows == 1 ? "Finding.Times.One" : "Finding.Times", UiHtml.Number(finding.Rows), Short(finding)));

    private static string Short(CountedFinding finding) => finding.Code == ProblemCode.Rounded ? PageTexts.Get("Bench.Rounded") : EngineText.InShort(Language, finding.Code);

    private static string WithExample(CountedFinding finding, string text)
    {
        var example = finding.Values.Count == 0 || finding.Code == ProblemCode.ValuesInside ? "" : EngineText.Found(Language, new Problem(finding.Code, finding.Values[0].Text, finding.Limit));
        return example.Length == 0 ? text : PageTexts.Get("Finding.Example", text, CleanText.Cut(example, ShortValue));
    }

    /// <summary>What to do about it. Nothing when a button says it.</summary>
    public static string? Advice(AdvisedFinding one)
    {
        ArgumentNullException.ThrowIfNull(one);
        return one.IsHeading ? PageTexts.Get("Bench.Headings")
            : one.Finding.Headings > 0 ? PageTexts.CountOf(one.Finding.Headings, "Bench.Headings.Some")
            : one.Advice.Any(advice => advice.Place == AdvicePlace.Step) ? null
            : EngineText.Advice(Language, new Problem(one.Finding.Code, null, one.Finding.Limit));
    }

    /// <summary>What the button does. A step that still has to be filled in has only its name.</summary>
    /// <param name="rows">The rows that it is about.</param>
    /// <param name="type">The type of the field.</param>
    public static string Button(Advice advice, int rows, IReadOnlyDictionary<string, RuleName> rules, FieldType type)
    {
        ArgumentNullException.ThrowIfNull(advice);
        return advice switch
        {
            { Rule: not null } => PageTexts.Get(rows == 1 ? "Solve.LeaveOut.One" : "Solve.LeaveOut"),
            { Step: FirstNumber, Meaning: { } first } => PageTexts.Get("Solve.Becomes", Line(advice.Step, rules, type), EngineText.Of(Language, first, type)),
            { Meaning: { } meaning } => PageTexts.Get("Solve.Means", EngineText.Of(Language, meaning, type)),
            { Step: WhenEmpty or Translate } => StepCatalog.Of(advice.Step).Name(Language),
            { Step: { } step, At: not null, Solves: false } => PageTexts.Get("Solve.Change", Line(step, rules, type)),
            { More.Count: > 0 } => string.Join(", ", advice.More.Prepend(advice.Step!).Select(step => Line(step, rules, type))),
            _ => Line(advice.Step!, rules, type),
        };
    }

    public static string Icon(Advice advice)
    {
        ArgumentNullException.ThrowIfNull(advice);
        return advice.Rule is { } rule ? RowRuleLook.IconOf(rule) : StepLook.IconOf(advice.Step!);
    }

    /// <summary>A field that the target does not have any more.</summary>
    public static string Gone(GoneField gone)
    {
        ArgumentNullException.ThrowIfNull(gone);
        return gone.Name.Length == 0 ? PageTexts.Get("Bench.FieldGone.Unnamed") : PageTexts.Get("Bench.FieldGone", gone.Name);
    }

    /// <summary>The columns with values that no field uses: maybe one of them was forgotten.</summary>
    public static string? FreeNames(BenchView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        var free = view.Free.Where(column => column.Samples.Count > 0).Select(column => PageTexts.ColumnOf(column.Name)).ToList();
        return free.Count == 0 ? null : PageTexts.Get("Bench.End.Free", string.Join(", ", free.Take(NamedColumns)) + (free.Count > NamedColumns ? " …" : ""));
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
    public static IHtmlContent Of(Value value) => StepLook.Of(new Outcome(value.Kind is ValueKind.Text or ValueKind.Error ? Value.Of(CleanText.Cut(NestedJson.Line(value.AsText()), ShortValue)) : value));

    /// <summary>A step as it stands in the chain. A saved rule is called by its name.</summary>
    /// <param name="type">The type of the field; nothing for a step that all fields share.</param>
    public static string Line(Step step, IReadOnlyDictionary<string, RuleName> rules, FieldType? type)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return step switch
        {
            SavedSteps saved when rules.TryGetValue(saved.Name, out var rule) => rule.Name,
            AppendColumn append => PageTexts.Get("Step.AppendColumn.Line", PageTexts.ColumnOf(append.Column)),
            WhenEmptyColumn other => PageTexts.Get("Step.WhenEmptyColumn.Line", PageTexts.ColumnOf(other.Column)),
            _ => EngineText.Line(Language, TypedValue.Show(step, type, Language)),
        };
    }

    private static HtmlString Plain(string text) => new(WebUtility.HtmlEncode(text));
}
