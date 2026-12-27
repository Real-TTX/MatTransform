using MatTransform.Core.Bench;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Rules;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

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

    /// <summary>Why it was not stored.</summary>
    public string? Note { get; init; }

    /// <summary>It is one part of a page, so it does not take the cursor.</summary>
    public bool IsPart { get; init; }
}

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

    /// <summary>The fields that a rule for the result can speak of. Only numbers are higher or come in tiers.</summary>
    public static List<Choice> Fields(RowRule rule, IEnumerable<TargetField> fields) =>
        [.. fields.Where(field => rule is not (ReportHigher or SortTiers) || field.Type is FieldType.Number or FieldType.WholeNumber or FieldType.Money).Select(field => new Choice(field.Id, field.Name))];

    /// <summary>The rule in one sentence.</summary>
    public static string Sentence(RunInput input, RulePlace place)
    {
        ArgumentNullException.ThrowIfNull(input);
        return input.RuleAt(place) is { } rule ? Terms(input).Sentence(Language, place.Stage, rule) : PageTexts.Get("RowRule.Gone");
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

    /// <summary>What a rule does to some rows, in one line.</summary>
    /// <param name="hits">The rows that it leaves out, changes or reports.</param>
    /// <param name="all">The rows that come to it.</param>
    public static string Effect(RuleEffect effect, int hits, int all) => (effect, hits) switch
    {
        (RuleEffect.Keeps, 0) => PageTexts.Get("Effect.AllStay"),
        (_, 0) => PageTexts.Get("Effect.Nothing"),
        (RuleEffect.Keeps, _) => PageTexts.Get("Effect.Keeps", PageTexts.CountOf(all - hits, "Effect.Stay"), PageTexts.CountOf(hits, "Effect.Fall")),
        _ => PageTexts.CountOf(hits, "Effect." + effect),
    };
}
