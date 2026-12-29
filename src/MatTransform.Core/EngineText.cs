using System.Globalization;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;

namespace MatTransform.Core;

/// <summary>
/// The words for what the engine says in codes. Every choice of the engine has the text <c>type.name</c>, for example <c>FieldType.Money</c>, and so has every kind of a step, a rule and a format.
/// </summary>
public static class EngineText
{
    /// <summary>More of a value from the file helps nobody to find it.</summary>
    private const int LongestValue = 60;

    /// <summary>All places a number can have: what stands in a form is stored again.</summary>
    private const string Places = ".############################";

    public static string Of<T>(string language, T choice, params object?[] values)
        where T : struct, Enum => TextCatalog.Get(language, typeof(T).Name + "." + choice, values);

    /// <summary>What a step, a rule for rows or a format is called.</summary>
    public static string Kind<T>(string language, T thing)
        where T : class => TextCatalog.Get(language, typeof(T).Name + "." + thing.GetType().Name);

    /// <summary>What is wrong with a value.</summary>
    public static string Of(string language, Problem problem)
    {
        ArgumentNullException.ThrowIfNull(problem);
        return Of(language, problem.Code, Found(language, problem), Number(language, problem.Limit));
    }

    /// <summary>What to do about it.</summary>
    public static string Advice(string language, Problem problem)
    {
        ArgumentNullException.ThrowIfNull(problem);
        return TextCatalog.Get(language, $"ProblemCode.{problem.Code}.Do");
    }

    /// <summary>A step with its settings, as it stands in a list: "„€“ entfernen".</summary>
    public static string Line(string language, Step step)
    {
        return step switch
        {
            RemoveText x => Get("Step.RemoveText.Line", Short(x.Text)),
            CutOff { Side: Side.Start } x => Get(x.Count == 1 ? "Step.CutOff.Start.One" : "Step.CutOff.Start", x.Count),
            CutOff x => Get(x.Count == 1 ? "Step.CutOff.End.One" : "Step.CutOff.End", x.Count),
            ReplaceText { With: "" } x => Get("Step.RemoveText.Line", Short(x.Find)),
            ReplaceText x => Get("Step.ReplaceText.Line", Short(x.Find), Short(x.With)),
            ChangeCase x => Of(language, x.Case),
            PutInFront x => Get("Step.PutInFront.Line", Short(x.Text)),
            AppendColumn x => Get("Step.AppendColumn.Line", Short(x.Column)),
            Translate x => Get(x.Words.Count == 1 ? "Step.Translate.Line.One" : "Step.Translate.Line", x.Words.Count),
            ReadNumber x => TextCatalog.Get(language, "Step.ReadNumber." + x.Style),
            Calculate x => TextCatalog.Get(language, $"Step.Calculate.{x.Calculation}.Line", Grouped(language, x.By)),
            RoundTo x => Get(x.Places == 1 ? "Step.RoundTo.Line.One" : "Step.RoundTo.Line", x.Places),
            KeepBetween { Maximum: null } x => Get("Step.KeepBetween.Minimum", Grouped(language, x.Minimum ?? 0)),
            KeepBetween { Minimum: null } x => Get("Step.KeepBetween.Maximum", Grouped(language, x.Maximum ?? 0)),
            KeepBetween x => Get("Step.KeepBetween.Line", Grouped(language, x.Minimum ?? 0), Grouped(language, x.Maximum ?? 0)),
            ReadDate x => TextCatalog.Get(language, "Step.ReadDate." + x.Style),
            ReadYesNo => Get("Step.ReadYesNo.Line"),
            EmptyWhen x => Get("Step.EmptyWhen.Line", Short(x.Text)),
            WhenEmpty x => Get("Step.WhenEmpty.Line", Short(x.Text)),
            WhenEmptyColumn x => Get("Step.WhenEmptyColumn.Line", Short(x.Column)),
            FixedValue x => Get("Step.FixedValue.Line", Short(x.Text)),
            _ => Kind(language, step),
        };

        string Get(string key, params object?[] values) => TextCatalog.Get(language, key, values);
    }

    /// <summary>The same in a word or two, for the many rows it happens in.</summary>
    public static string InShort(string language, ProblemCode code) => TextCatalog.Get(language, $"ProblemCode.{code}.Short");

    /// <summary>A value of a file: a text in quotes. A number may be one for an article, so its digits stand in no groups.</summary>
    public static string Of(string language, Value value) => value.Kind switch
    {
        ValueKind.Empty => TextCatalog.Get(language, "Value.Empty"),
        ValueKind.Number => Number(language, value.Number)!,
        ValueKind.Date => Of(language, value.Date),
        ValueKind.YesNo => Of(language, value.YesNo),
        _ => TextCatalog.Get(language, "Value.Text", Short(value.AsText())),
    };

    /// <summary>A value in a field: an amount stands in groups, and a price has at least its two places.</summary>
    public static string Of(string language, Value value, FieldType? type) => (value.Kind, type) switch
    {
        (ValueKind.Number, FieldType.Money) => value.Number.ToString("#,##0.00" + Places[3..], CultureInfo.GetCultureInfo(language)),
        (ValueKind.Number, FieldType.Number or FieldType.WholeNumber) => Grouped(language, value.Number),
        _ => Of(language, value),
    };

    /// <summary>A value of a file as an example, without quotes.</summary>
    public static string Of(string language, FoundSample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        return sample.Kind switch
        {
            ValueKind.Number when decimal.TryParse(sample.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) => Number(language, number)!,
            ValueKind.Date when DateTime.TryParse(sample.Text, CultureInfo.InvariantCulture, out var date) => Of(language, date),
            ValueKind.YesNo when bool.TryParse(sample.Text, out var yes) => Of(language, yes),
            _ => sample.Text,
        };
    }

    /// <summary>A number for a field of a form.</summary>
    public static string? Number(string language, decimal? number) => number?.ToString("0" + Places, CultureInfo.GetCultureInfo(language));

    private static string Of(string language, DateTime date) => date.ToString(TextCatalog.Get(language, date.TimeOfDay == TimeSpan.Zero ? "Value.Date" : "Value.DateTime"), CultureInfo.GetCultureInfo(language));

    private static string Of(string language, bool yes) => TextCatalog.Get(language, yes ? "Value.Yes" : "Value.No");

    private static string Grouped(string language, decimal number) => number.ToString("#,##0" + Places, CultureInfo.GetCultureInfo(language));

    private static string Short(string text) => CleanText.Cut(text, LongestValue);

    /// <summary>The value a problem is about. What the engine has calculated comes with a point; what stands in the file stays as it stands there.</summary>
    public static string Found(string language, Problem problem) =>
        problem.Code is ProblemCode.NotWhole or ProblemCode.NumberTooBig or ProblemCode.Rounded or ProblemCode.RoundsToZero or ProblemCode.BelowMinimum or ProblemCode.AboveMaximum
        && decimal.TryParse(problem.Found, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
            ? Grouped(language, number)
            : Short(problem.Found ?? "");
}
