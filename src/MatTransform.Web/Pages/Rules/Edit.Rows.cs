using MatTransform.Core.Documents;
using MatTransform.Core.Rules;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Infrastructure.Rules;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Rules;

/// <summary>The part for a rule that works on whole rows. It has one form in place of the steps, and is tried with a list that was imported.</summary>
public sealed partial class EditModel
{
    /// <summary>The target of a rule for the result.</summary>
    [BindProperty]
    public long? TargetId { get; set; }

    /// <summary>The form of the rule. Its list of columns or tiers stands in <see cref="From"/> and <see cref="To"/>.</summary>
    [BindProperty]
    public RowRuleInput Whole { get; set; } = new();

    /// <summary>The kind that the form was drawn for. With another one its fields mean something else.</summary>
    [BindProperty]
    public string? Drawn { get; set; }

    /// <summary>The list that it is tried with.</summary>
    [BindProperty]
    public long? Delivery { get; set; }

    /// <summary>The suppliers and rules that use it.</summary>
    public IReadOnlyList<string> Uses { get; private set; } = [];

    public IReadOnlyList<RuleTarget> Targets { get; private set; } = [];

    public IReadOnlyList<RowOffer> Offers => RowCatalog.For(Stage);

    public RowForm? Row { get; private set; }

    public RuleTrial Trial { get; private set; } = null!;

    /// <summary>The page for another place, another kind or another target.</summary>
    private string DrawnNow => $"{Stage} {Whole.Kind} {TargetId}";

    private async Task FillAsync(RowRule? rule)
    {
        if (rule is not null)
        {
            Targets = await trials.TargetsAsync(Person, Ct);
            Whole = RowRuleInput.Fill(PageTexts.Language, rule, TypeOf);
            Drawn = DrawnNow;
        }
    }

    private async Task<RuleContent> ContentAsync()
    {
        if (!Stage.IsForRows())
        {
            return new RuleContent(Steps);
        }

        Targets = await trials.TargetsAsync(Person, Ct);
        return new RuleContent(Row: TypedRule().Read(Stage, PageTexts.Language, TypeOf));
    }

    private async Task DrawRuleAsync()
    {
        Targets = await trials.TargetsAsync(Person, Ct);
        if (Stage == RuleStage.Result && Targets.All(target => target.Id != TargetId))
        {
            TargetId = Targets.Count == 1 ? Targets[0].Id : null;
        }

        var offer = RowCatalog.Find(Whole.Kind, Stage) ?? Offers[0];
        var input = Whole;
        if (Request.Method == HttpMethods.Post)
        {
            input = TypedRule();
        }

        Whole = input = input with { Kind = offer.Key };
        if (Drawn != DrawnNow)
        {
            Whole = input = RowRuleInput.Fill(PageTexts.Language, offer.Rule is SortTiers ? new SortTiers(Target?.Tiers ?? []) : offer.Rule, TypeOf);
            Drawn = DrawnNow;
            foreach (var name in new[] { nameof(input.Of), nameof(input.Comparison), nameof(input.Value), nameof(input.Keep), nameof(input.Than), nameof(From), nameof(To) })
            {
                ModelState.Remove(name); // the form begins anew
            }
        }

        var (rule, problem) = ((RowRule?)null, (string?)null);
        try
        {
            rule = input.Read(Stage, PageTexts.Language, TypeOf);
        }
        catch (RuleException ex)
        {
            problem = ex.OnlyMissing || !ModelState.IsValid ? null : T(ex.Key, [.. ex.Values]);
        }

        Trial = await trials.RunAsync(Person, Stage, TargetId, rule, Delivery, Ct);
        Delivery = Trial.Chosen;
        var names = Stage == RuleStage.Rows ? Trial.Columns.Select(column => new Choice(column, PageTexts.ColumnOf(column))).ToList() : RowRuleLook.Fields(offer.Rule, Target?.Fields ?? []);
        names.AddRange(new[] { input.Of, input.Than }.Concat(input.From).Concat(input.To).OfType<string>().Where(name => name.Length > 0 && Stage == RuleStage.Rows && names.TrueForAll(one => !string.Equals(one.Value, name, StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase).Select(name => new Choice(name, PageTexts.ColumnOf(name)))); // the list that it is tried with may not have the column
        Row = new RowForm(Stage, offer, input, null, Trial.Tried, problem, Here, FormId)
        {
            Names = names,
            Values = Trial.Chosen is { } list && RowRuleLook.NeedsValue(offer, input, Trial.Tried) ? await trials.ValuesAsync(Person, Stage, list, input.Of!, Ct) : [],
            IsPart = true,
        };
    }

    private RuleTarget? Target => Targets.FirstOrDefault(target => target.Id == TargetId);

    private FieldType? TypeOf(string id) => Stage == RuleStage.Rows ? null : Target?.Fields.FirstOrDefault(field => field.Id == id)?.Type;

    private RowRuleInput TypedRule() => Whole with { From = From, To = To };
}
