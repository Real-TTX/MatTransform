using MatTransform.Core.Bench;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;
using MatTransform.Infrastructure.Rules;

namespace MatTransform.Web.Infrastructure;

/// <summary>The dialog in which a rule for whole rows is chosen.</summary>
/// <param name="Form">The id of the form below the dialog, which goes along.</param>
public sealed record RowChoice(IReadOnlyList<RowOffer> Offers, string Here, string Form);

/// <summary>The dialog with the settings of a rule for whole rows.</summary>
/// <param name="At">Its key in the list; nothing for a new one.</param>
/// <param name="Tried">What it does with the file.</param>
/// <param name="Problem">Why it cannot be tried yet.</param>
public sealed record RowForm(RuleStage Stage, RowOffer Offer, RowRuleInput Input, string? At, TriedRule? Tried, string? Problem, string Here, string Form)
{
    /// <summary>The columns of the file or the fields.</summary>
    public IReadOnlyList<Choice> Names { get; init; } = [];

    /// <summary>The saved rules by their key.</summary>
    public IReadOnlyList<Choice> Rules { get; init; } = [];

    /// <summary>The saved rule that is chosen, and what it does.</summary>
    public SavedChoice? Saved { get; init; }

    /// <summary>Why it was not stored.</summary>
    public string? Note { get; init; }

    /// <summary>What stands most often where the rule looks, for a value that is still missing or finds nothing.</summary>
    public IReadOnlyList<RuleValue> Values { get; init; } = [];

    /// <summary>How the typed value was understood, when that is not obvious.</summary>
    public string? ReadAs => Offer.Rule.Condition() is null ? null : ConditionValue.ReadAs(Input.Comparison, Input.Value, PageTexts.Language);

    /// <summary>It is one part of a page, so it does not take the cursor.</summary>
    public bool IsPart { get; init; }
}

/// <param name="Id">The number in its address.</param>
public sealed record SavedChoice(long Id, string Text);

/// <summary>The dialog that asks for the name under which something is kept as a rule.</summary>
/// <param name="Handler">What takes the name.</param>
/// <param name="At">The key of the rule; nothing for the steps of a field.</param>
public sealed record KeepForm(string Handler, string? At, string? Name, string Here, string Form, string? Note);

/// <summary>A rule and how many rows it has left out.</summary>
/// <param name="Place">Where it is in the workbench.</param>
public sealed record LeftOut(int Rows, string Rule, string Place);

/// <summary>The words and pictures for rules that work on whole rows.</summary>
public static class RowRuleLook
{
    private const int LongestValue = 40;

    private static string Language => PageTexts.Language;

    public static RuleTerms Terms(RunInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return new RuleTerms(input.RuleFields(), input.RuleNames, PageTexts.ColumnOf);
    }

    public static string IconOf(RowRule? rule) => rule switch
    {
        DropWhen => "minus",
        KeepWhen => "filter",
        ReportWhen or ReportHigher => "message-square",
        DropRepeated => "copy",
        FillFromAbove => "fill",
        SortTiers => "sort-asc",
        _ => "wrench",
    };

    /// <summary>The fields that a rule for the result can speak of. Only numbers come in tiers, and only prices that have a value from somewhere are higher than others.</summary>
    /// <param name="isFilled">Whether a field gets a value; nothing when nobody knows that yet.</param>
    public static List<Choice> Fields(RowRule rule, IEnumerable<TargetField> fields, Func<string, bool>? isFilled = null) =>
        [.. fields.Where(field => rule switch
        {
            ReportHigher => field.Type == FieldType.Money && isFilled?.Invoke(field.Id) != false,
            SortTiers => TypedValue.IsNumber(field.Type),
            _ => true,
        }).Select(field => new Choice(field.Id, field.Name))];

    /// <summary>Somebody is looking for a value, and it is still missing or stands nowhere.</summary>
    public static bool NeedsValue(RowOffer offer, RowRuleInput input, TriedRule? tried)
    {
        ArgumentNullException.ThrowIfNull(offer);
        ArgumentNullException.ThrowIfNull(input);
        return offer.Rule.Condition() is not null && !string.IsNullOrEmpty(input.Of) && input.Comparison is Comparison.Is or Comparison.IsNot or Comparison.Contains or Comparison.StartsWith
            && tried is null or { Missing: null, Done: { Rows: 0 } or { TakesAll: true } };
    }

    /// <summary>The rule in one sentence.</summary>
    public static string Sentence(RunInput input, RulePlace place)
    {
        ArgumentNullException.ThrowIfNull(input);
        return input.RuleAt(place) is { } rule ? Terms(input).Sentence(Language, place.Stage, rule) : PageTexts.Get("RowRule.Gone");
    }

    /// <summary>What a saved rule does.</summary>
    public static string Sentence(RuleLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.Rule is null ? "" : new RuleTerms(line.Fields, new Dictionary<string, string>(), PageTexts.ColumnOf).Sentence(Language, line.Stage.ForEngine(), line.Rule);
    }

    /// <summary>What the line below the name of a rule says. A saved one says what the rule does that it stands for.</summary>
    /// <param name="meant">Nothing when that one is gone.</param>
    public static string Text(RuleTerms terms, Stage stage, RowRule rule, RowRule? meant)
    {
        ArgumentNullException.ThrowIfNull(terms);
        return rule is not SavedRowRule || meant is null ? terms.Text(Language, stage, rule) : PageTexts.Get("RowRules.Saved", terms.Text(Language, stage, meant));
    }

    /// <summary>What somebody should know about a row: "without net price", or what a rule has found.</summary>
    /// <param name="rule">What the rule is called that has found it.</param>
    public static string Note(RowNote note, string? rule)
    {
        ArgumentNullException.ThrowIfNull(note);
        return note switch
        {
            { Rule: not null } => rule ?? "",
            { Field: { } field, Problem.Code: ProblemCode.Missing } => PageTexts.Get("RowRules.Without", field.Name),
            { Field: { } field } => PageTexts.Get("Finding.Field", field.Name, EngineText.InShort(Language, note.Problem.Code)),
            _ => EngineText.InShort(Language, note.Problem.Code),
        };
    }

    /// <summary>What a rule has found in some rows: "Net price is higher than list price".</summary>
    public static string? Reported(RunInput input, CountedFinding finding)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(finding);
        if (finding.By() is not { } place || input.RuleAt(place) is not { } rule)
        {
            return null;
        }

        return finding.Code == ProblemCode.Reported && input.Meant(rule) is { } meant ? Terms(input).Reported(Language, place.Stage, meant) : Terms(input).Sentence(Language, place.Stage, rule);
    }

    public static string Lack(RunInput input, RuleLack lack)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(lack);
        return PageTexts.Get("RuleLack." + lack.Fault, Sentence(input, lack.Place), lack.Fault == RuleFault.ColumnMissing ? PageTexts.ColumnOf(lack.What) : lack.What);
    }

    /// <summary>The rules that have left rows out, in the order in which they run.</summary>
    public static IReadOnlyList<LeftOut> LeftOut(RunInput input, IReadOnlyList<RuleTally> rules) =>
        [.. rules.Where(rule => rule.Dropped > 0).OrderBy(rule => rule.Stage).ThenBy(rule => rule.Rule).Select(rule => Of(input, rule))];

    private static LeftOut Of(RunInput input, RuleTally rule)
    {
        var place = new RulePlace(rule.Stage, rule.Rule);
        return new LeftOut(rule.Dropped, Sentence(input, place), WorkPlace.Of(place));
    }

    /// <summary>What a rule does to the rows that come to it, in one line.</summary>
    public static string Effect(RowRule rule, RuleTally done)
    {
        ArgumentNullException.ThrowIfNull(done);
        return rule.Effect() switch
        {
            _ when done.TakesAll => PageTexts.Get("Effect.TakesAll"),
            RuleEffect.Keeps when done.Rows == 0 => PageTexts.Get("Effect.AllStay"),
            _ when done.Rows == 0 => PageTexts.Get("Effect.Nothing"),
            RuleEffect.Keeps => PageTexts.Get("Effect.Keeps", PageTexts.CountOf(done.Reached - done.Rows, "Effect.Stay"), PageTexts.CountOf(done.Rows, "Effect.Fall")),
            { } effect => PageTexts.CountOf(done.Rows, "Effect." + effect),
        };
    }

    /// <summary>How the line of <see cref="Effect"/> looks.</summary>
    public static string EffectStyle(RuleTally done)
    {
        ArgumentNullException.ThrowIfNull(done);
        return done.TakesAll ? "is-all" : done.Rows == 0 ? "is-none" : "";
    }

    /// <summary>What somebody should know about it as well.</summary>
    /// <param name="unsure">The rows whose value the rule cannot compare.</param>
    public static IEnumerable<string> Remarks(RowRule rule, RuleTally done, int unsure)
    {
        ArgumentNullException.ThrowIfNull(done);
        if (done.Ignored > 0)
        {
            yield return PageTexts.CountOf(done.Ignored, "Effect.Ignored");
        }

        if (unsure > 0)
        {
            yield return PageTexts.CountOf(unsure, rule.Condition() is { AsksForDay: true } ? "Effect.Unsure.Day" : "Effect.Unsure");
        }

        if (done.Lost > 0)
        {
            yield return PageTexts.CountOf(done.Lost, "Effect.Lost");
        }
    }

    /// <summary>What was tried cannot do anything here, and why.</summary>
    /// <param name="stage">Where the rule stands.</param>
    public static string? Useless(TriedRule tried, RuleStage stage)
    {
        ArgumentNullException.ThrowIfNull(tried);
        return tried switch
        {
            { Missing: { } column } when stage == RuleStage.Rows => PageTexts.Get("Trial.Missing", PageTexts.ColumnOf(column)),
            { Missing: not null } => PageTexts.Get("Trial.Missing.Field"),
            { Empty: { } empty } => PageTexts.Get("Trial.Empty", empty.Field?.Name ?? PageTexts.ColumnOf(empty.Name)),
            _ => null,
        };
    }

    /// <summary>A value of the file the way it has to be typed. Nothing when it would be read as another one then.</summary>
    public static string? Typed(Value value)
    {
        var text = value.Kind == ValueKind.Number ? EngineText.Number(Language, value.Number)! : value.AsText().Trim();
        return text.Length is 0 or > LongestValue || (value.Kind == ValueKind.Text && ConditionValue.ReadAs(Comparison.Is, text, Language) is not null) ? null : text;
    }

    /// <summary>The tiers of a row that have something in them: "100 · 10 · 50".</summary>
    /// <param name="cells">The quantity and the price of each tier.</param>
    public static string Tiers(IReadOnlyList<Value> cells) =>
        string.Join(" · ", cells.Chunk(2).Where(tier => !Array.TrueForAll(tier, value => value.IsBlank || value is { Kind: ValueKind.Number, Number: 0 })).Select(tier => tier[0].IsBlank ? "–" : EngineText.Of(Language, tier[0])));
}
