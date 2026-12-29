using MatTransform.Core.Bench;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Workbench;

/// <summary>What the stations for the rows and for the result do, and keeping steps and rules in the collection.</summary>
public sealed partial class IndexModel
{
    private const string NewRule = "rule-new";
    private int? _put; // the place that a rule has got

    /// <summary>The form of a rule for whole rows. Its list of columns or tiers stands in <see cref="From"/> and <see cref="To"/>.</summary>
    [BindProperty]
    public RowRuleInput Whole { get; set; } = new();

    public RowChoice? RowCatalog { get; private set; }

    public RowForm? RowDialog { get; private set; }

    public KeepForm? Keeping { get; private set; }

    public Task<IActionResult> OnPostRuleSwitchAsync() => ChangeAsync((content, _) => RuleEdit.Switch(content, RowStage, At));

    public Task<IActionResult> OnPostRuleSortAsync() => ChangeAsync((content, _) => RuleEdit.Sort(content, RowStage, Order));

    public Task<IActionResult> OnPostRuleRemoveAsync() => RemoveAsync("Bench.Removed.Rule", (content, _) =>
    {
        var rules = RuleEdit.Of(content.Profile, RowStage);
        Cursor = rules.Count < 2 ? NewRule : $"rule-{Math.Min(StepKeys.Find(rules, At), rules.Count - 2)}"; // the next one, or the last one that is left
        return RuleEdit.Remove(content, RowStage, At);
    });

    public async Task<IActionResult> OnPostRuleCatalogAsync()
    {
        var page = await ShowRulesAsync();
        RowCatalog = new RowChoice([.. Core.Rules.RowCatalog.For(RowStage, inFile: true).Where(offer => offer.Rule is not SavedRowRule || SavedRules().Count > 0)], Here, FormId);
        return page;
    }

    public async Task<IActionResult> OnPostRuleChooseAsync()
    {
        var page = await ShowRulesAsync();
        var offer = OfferedRule();
        await AskRuleAsync(offer, RowRuleInput.Fill(PageTexts.Language, Begin(offer.Rule), TypeOfRuled), null);
        return page;
    }

    public async Task<IActionResult> OnPostRuleOpenAsync()
    {
        var page = await ShowRulesAsync();
        if (RuleAt(At) is { } rule)
        {
            await AskRuleAsync(Core.Rules.RowCatalog.Of(rule, RowStage), RowRuleInput.Fill(PageTexts.Language, rule, TypeOfRuled), At);
        }
        else
        {
            AddError(null, T("Page.Conflict"));
        }

        return page;
    }

    /// <summary>What the rule does with the file, with the settings that are typed right now.</summary>
    public async Task<IActionResult> OnPostRuleTryAsync()
    {
        var page = await ShowRulesAsync();
        await AskRuleAsync(OfferedRule(), TypedRule(), At);
        return page;
    }

    public Task<IActionResult> OnPostRulePutAsync() => PutRuleAsync();

    /// <summary>Asks for the name of the rule. What was typed into its form is stored first, so nothing of it is lost.</summary>
    public async Task<IActionResult> OnPostRuleKeepAsync()
    {
        var page = await PutRuleAsync();
        if (_put is { } at)
        {
            var name = RowRuleLook.Terms(View.Input).Sentence(PageTexts.Language, RowStage.ForEngine(), RowRules[at]);
            Keeping = new KeepForm("RuleKept", StepKeys.Of(RowRules)[at], CleanText.Cut(name, Limits.Name - 1), Here, FormId, null);
        }

        return page;
    }

    public Task<IActionResult> OnPostRuleKeptAsync() => KeepAsync("RuleKept", At, () => bench.KeepRuleAsync(Person, Draft, Revision, RowStage, At ?? throw new NotFoundException(), Name, Ct));

    /// <summary>Asks for a name for the steps of the field.</summary>
    public async Task<IActionResult> OnPostKeepAsync()
    {
        var page = await ShowFieldAsync();
        Cursor = "keep";
        var name = string.Join(", ", Steps.Select(step => BenchText.Line(step, View.Rules, TypeOf(View))));
        Keeping = new KeepForm("Kept", null, CleanText.Cut(name, Limits.Name - 1), Here, FormId, null);
        return page;
    }

    public Task<IActionResult> OnPostKeptAsync()
    {
        Cursor = "step-0";
        return KeepAsync("Kept", null, () => bench.KeepStepsAsync(Person, Draft, Revision, Field ?? throw new NotFoundException(), Name, Ct));
    }

    /// <summary>Whoever works on the rules has a stage: the others have none of these buttons.</summary>
    private RuleStage RowStage => Place.Rules ?? throw new NotFoundException();

    private async Task<IActionResult> KeepAsync(string handler, string? at, Func<Task> keep)
    {
        if (await TryAsync(keep, keepTyped: true))
        {
            ModelState.Clear();
            Said = new Said(T("Bench.Kept"));
            return await ShowAsync();
        }

        var page = await ShowAsync();
        Keeping = new KeepForm(handler, at, Name, Here, FormId, Newer ? T("Page.Conflict") : string.Join(' ', ModelState[""]?.Errors.Select(error => error.ErrorMessage) ?? []));
        return page;
    }

    /// <summary>What is refused stays open with everything that was typed.</summary>
    private async Task<IActionResult> PutRuleAsync()
    {
        var placed = 0;
        if (await TryAsync(async () => placed = await bench.PutRuleAsync(Person, Draft, Revision, RowStage, At, fields => TypedRule().Read(RowStage, PageTexts.Language, id => fields.Find(id)?.Field.Type), Ct), keepTyped: true))
        {
            ModelState.Clear();
            (_put, Cursor) = (placed, $"rule-{placed}");
            var stored = await ShowAsync();
            if (View.RowRules!.Rules[placed] is not { Meant: { } meant, Tally: null or { Rows: > 0 } } || Shows(meant) is not { } show)
            {
                return stored;
            }

            (Row, Shape) = (null, Place.With(show).Shape); // the rows that the rule hits may be anywhere in the file
            return await ShowAsync();
        }

        var page = await ShowRulesAsync();
        if (Newer && IsAgain && ReadRule() is { } sent && StepKeys.Of([sent]).Intersect(StepKeys.Of(RowRules)).Any())
        {
            WasLost = true; // it has been stored the first time
            return page;
        }

        await AskRuleAsync(OfferedRule(), TypedRule(), At, Newer ? T("Page.Conflict") : string.Join(' ', ModelState[""]?.Errors.Select(error => error.ErrorMessage) ?? []));
        return page;
    }

    private static RowShow? Shows(RowRule rule) => rule.Effect() switch
    {
        RuleEffect.Drops or RuleEffect.Keeps => RowShow.Left,
        RuleEffect.Reports => RowShow.Notes,
        _ => null,
    };

    private IReadOnlyList<RowRule> RowRules => RuleEdit.Of(View.Content.Profile, RowStage);

    private RowRule? RuleAt(string? key) => StepKeys.Of(RowRules).Index().Where(one => one.Item == key).Select(one => RowRules[one.Index]).FirstOrDefault();

    private RowOffer OfferedRule() => Core.Rules.RowCatalog.Find(Offer, RowStage, inFile: true) ?? throw new NotFoundException();

    private RowRuleInput TypedRule() => Whole with { Kind = Offer, From = From, To = To };

    /// <summary>The rule as it was typed; nothing when something is missing.</summary>
    private RowRule? ReadRule()
    {
        try
        {
            return TypedRule().Read(RowStage, PageTexts.Language, TypeOfRuled);
        }
        catch (RuleException)
        {
            return null;
        }
    }

    private FieldType? TypeOfRuled(string id) => RowStage == RuleStage.Rows ? null : View.Input.Fields.FirstOrDefault(field => field.Id == id)?.Type;

    /// <summary>How the form begins. Duplicates are mostly looked for in the number of the article, and the tiers are known.</summary>
    private RowRule Begin(RowRule rule) => rule switch
    {
        DropRepeated repeated when View.Marks.FirstOrDefault(mark => mark.Row.Field.Required) is { } first => repeated with { Of = (RowStage == RuleStage.Rows ? first.Column : first.Key) ?? "" },
        SortTiers => new SortTiers(Core.Rules.RowCatalog.TiersOf(new FieldList([.. View.Marks.Select(mark => mark.Row)]))),
        _ => rule,
    };

    /// <summary>Opens the rule that fills the empty cells in the column of the field.</summary>
    public async Task<IActionResult> OnPostFillAsync()
    {
        await ShowFieldAsync();
        return await AskNewRuleAsync(RuleStage.Rows, new FillFromAbove(View.Field?.Mark.Column ?? throw new NotFoundException()));
    }

    /// <summary>Goes to the station of the rule with its form open, filled in as far as possible.</summary>
    private async Task<IActionResult> AskNewRuleAsync(RuleStage stage, RowRule rule)
    {
        (Station, Field, Row, Shape) = (stage.ToString(), null, null, null);
        var page = await ShowRulesAsync();
        await AskRuleAsync(Core.Rules.RowCatalog.Of(rule, RowStage), RowRuleInput.Fill(PageTexts.Language, rule, TypeOfRuled), null);
        return page;
    }

    /// <summary>The rules of the station, for a dialog above them.</summary>
    private async Task<IActionResult> ShowRulesAsync()
    {
        _ = RowStage;
        Cursor = NewRule;
        return await ShowAsync();
    }

    /// <param name="at">The key of the rule it is about; nothing for a new one.</param>
    /// <param name="note">Why it was not stored.</param>
    private async Task AskRuleAsync(RowOffer offer, RowRuleInput input, string? at, string? note = null)
    {
        var (tried, problem) = ((TriedRule?)null, (string?)null);
        var names = RowStage == RuleStage.Rows ? View.Columns.Select(BenchText.Choice).ToList() : RowRuleLook.Fields(offer.Rule, View.Marks.Select(mark => mark.Row.Field), id => ProfileEdit.IsFilled(ProfileEdit.Of(View.Content, id)));
        names.AddRange(new[] { input.Of, input.Than }.Concat(input.From).Concat(input.To).OfType<string>().Where(name => name.Length > 0 && names.TrueForAll(one => !string.Equals(one.Value, name, StringComparison.OrdinalIgnoreCase))).Distinct()
            .Select(name => new Choice(name, RowStage == RuleStage.Rows ? T("Bench.ColumnGone", PageTexts.ColumnOf(name)) : View.Input.Fields.FirstOrDefault(field => field.Id == name)?.Name ?? T("Bench.FieldGone.Short", View.Input.GoneRuleFields.GetValueOrDefault(name, "")))));
        if (at is not null && RuleAt(at) is null)
        {
            (at, note) = (null, T("Bench.RuleGone")); // somebody else has removed or changed it
        }

        Cursor = at is null ? NewRule : $"rule-{StepKeys.Find(RowRules, at)}";
        try
        {
            var rule = input.Read(RowStage, PageTexts.Language, TypeOfRuled);
            tried = await bench.TryRuleAsync(Person, Draft, RowStage, (content, _) =>
            {
                var changed = at is null ? RuleEdit.Add(content, RowStage, rule, out var place, View.Meant) : RuleEdit.Change(content, RowStage, at, rule, out place);
                return (RuleEdit.Of(changed.Profile, RowStage)[place].Off ? RuleEdit.Switch(changed, RowStage, StepKeys.Of(RuleEdit.Of(changed.Profile, RowStage))[place]) : changed, place);
            }, Ct);
        }
        catch (RuleException ex)
        {
            problem = ex.OnlyMissing || !ModelState.IsValid ? null : T(ex.Key, [.. ex.Values]); // a field that was refused says it itself
        }

        RowDialog = new RowForm(RowStage, offer, input, at, tried, problem, Here, FormId)
        {
            Names = names,
            Values = RowRuleLook.NeedsValue(offer, input, tried) ? await bench.ValuesAsync(Person, Draft, RowStage, at, input.Of!, Ct) : [],
            Rules = SavedRules(),
            Saved = input.Rule is { } saved && View.Rules.GetValueOrDefault(saved) is { Row: { } does } known ? new SavedChoice(known.Id, RowRuleLook.Terms(View.Input).Sentence(PageTexts.Language, RowStage.ForEngine(), does)) : null,
            Note = note,
        };
    }

    private IReadOnlyList<Choice> SavedRules() =>
        [.. View.Rules.Where(rule => rule.Value.IsFor(RowStage, View.Draft.TargetId)).Select(rule => new Choice(rule.Key, rule.Value.Name)).OrderBy(rule => rule.Label, StringComparer.CurrentCultureIgnoreCase)];
}
