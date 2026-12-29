using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Core.Rules;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;
using MatTransform.Infrastructure.Rules;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace MatTransform.Web.Pages.Rules;

/// <summary>
/// One rule: its steps and what they make of typed values. "new" in the address stands for one that is not there yet. Nothing is stored before "save": until then the steps travel in a hidden
/// field from page to page.
/// </summary>
[Needs(Right.EditProfiles)]
[RequestSizeLimit(Limits.RuleRequest)]
public sealed partial class EditModel(RuleService rules, RuleTrialService trials) : PersonPage
{
    private const string New = "new";
    private const string FormId = "rule";
    private const string NewStep = "step-new";

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public RuleStage Stage { get; set; }

    [BindProperty]
    public string? Description { get; set; }

    /// <summary>The steps as JSON.</summary>
    [BindProperty]
    public string? Document { get; set; }

    [BindProperty]
    [DisplayFormat(ConvertEmptyStringToNull = false)]
    public string? TestValues { get; set; }

    /// <summary>The test value that the chain shows.</summary>
    [BindProperty]
    public int Line { get; set; }

    [BindProperty]
    public uint Version { get; set; }

    /// <summary>The form of a step.</summary>
    [BindProperty]
    public StepInput Input { get; set; } = new();

    /// <summary>The word list of that form. Lists that are not empty at the start are not filled in from a form, so they stand here on their own.</summary>
    [BindProperty]
    public List<string?> From { get; set; } = [];

    [BindProperty]
    public List<string?> To { get; set; } = [];

    /// <summary>The key of the step that somebody has chosen.</summary>
    [BindProperty]
    public string? Offer { get; set; }

    /// <summary>The key of the step that somebody changes.</summary>
    [BindProperty]
    public string? At { get; set; }

    /// <summary>The keys of the steps in their new order.</summary>
    [BindProperty]
    public List<string> Order { get; set; } = [];

    /// <summary>The name of the rule as it is stored; nothing for a new one.</summary>
    public string? Stored { get; private set; }

    public string Here { get; private set; } = "";

    public IReadOnlyList<Step> Steps { get; private set; } = [];

    public IReadOnlyList<ProbedValue> Probed { get; private set; } = [];

    /// <summary>Why the steps cannot run.</summary>
    public string? Problem { get; private set; }

    public Chain Chain { get; private set; } = null!;

    public StepChoice? Catalog { get; private set; }

    public StepForm? Dialog { get; private set; }

    /// <summary>The id of the button that has the cursor once the dialog is closed.</summary>
    public string Cursor { get; private set; } = NewStep;

    public override void OnPageHandlerExecuting(PageHandlerExecutingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (Document is null)
        {
            return;
        }

        try
        {
            Steps = EngineJson.Read<RuleContent>(Document).Steps ?? [];
            if (!Steps.Contains(null!))
            {
                return;
            }
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            // like a step without its kind
        }

        context.Result = BadRequest(); // nobody types into this field
    }

    public async Task OnGetAsync(string rule)
    {
        await LoadAsync(rule, fill: true);
        await DrawAsync();
    }

    public async Task<IActionResult> OnPostSaveAsync(string rule)
    {
        var profiles = 0;
        if (await TryAsync(async () => profiles = await rules.SaveAsync(Person, Number(rule), new RuleInput(Name, Stage, Description, await ContentAsync(), TestValues, Version, TargetId), Ct), keepTyped: true))
        {
            Flash(profiles == 0 ? T("Rules.Saved") : T(profiles == 1 ? "Rules.SavedFor.One" : "Rules.SavedFor", profiles));
            return Redirect("/rules");
        }

        return await ShowAsync(rule);
    }

    public async Task<IActionResult> OnPostDeleteAsync(string rule)
    {
        if (await TryAsync(() => rules.DeleteAsync(Person, Number(rule) ?? throw new NotFoundException(), Ct)))
        {
            Flash(T("Rules.Deleted"));
            return Redirect("/rules");
        }

        return await ShowAsync(rule);
    }

    /// <summary>The page for what is typed right now.</summary>
    public Task<IActionResult> OnPostProbeAsync(string rule) => ShowAsync(rule);

    public async Task<IActionResult> OnPostCatalogAsync(string rule)
    {
        var page = await ShowAsync(rule);
        Catalog = new StepChoice(StepCatalog.For(Stage), Here, FormId);
        return page;
    }

    /// <summary>A step without settings is there at once, the others ask for them first.</summary>
    public async Task<IActionResult> OnPostChooseAsync(string rule)
    {
        var offer = StepCatalog.Find(Offer) ?? throw new NotFoundException();
        if (offer.Ready)
        {
            Add(offer.Step);
            return await ShowAsync(rule);
        }

        var page = await ShowAsync(rule);
        Ask(offer, StepInput.Of(PageTexts.Language, offer.Step));
        return page;
    }

    public async Task<IActionResult> OnPostOpenAsync(string rule)
    {
        var step = Steps[Place];
        var page = await ShowAsync(rule);
        Cursor = IdOf(Place);
        Ask(StepCatalog.Of(step), StepInput.Of(PageTexts.Language, Shown(step)));
        return page;
    }

    /// <summary>What the step makes of the values, with the settings that are typed right now.</summary>
    public async Task<IActionResult> OnPostTryAsync(string rule)
    {
        var page = await ShowAsync(rule);
        AskAgain();
        return page;
    }

    public async Task<IActionResult> OnPostPutAsync(string rule)
    {
        var done = await TryAsync(() =>
        {
            var step = Meant(Typed().Read(PageTexts.Language));
            if (At is null)
            {
                Add(step);
            }
            else
            {
                var at = Place;
                Steps = [.. Steps.Select((old, place) => place == at ? step with { Off = old.Off } : old)];
                Cursor = IdOf(at);
            }

            return Task.CompletedTask;
        });
        var page = await ShowAsync(rule);
        if (!done)
        {
            AskAgain();
        }

        return page;
    }

    public Task<IActionResult> OnPostRemoveAsync(string rule)
    {
        var at = Place;
        Steps = [.. Steps.Where((_, place) => place != at)];
        Cursor = IdOf(Math.Min(at, Steps.Count - 1)); // the next one, or the last one that is left
        return ShowAsync(rule);
    }

    public Task<IActionResult> OnPostSwitchAsync(string rule)
    {
        var at = Place;
        Steps = [.. Steps.Select((step, place) => place == at ? step with { Off = !step.Off } : step)];
        return ShowAsync(rule);
    }

    public async Task<IActionResult> OnPostSortAsync(string rule)
    {
        await TryAsync(() =>
        {
            Steps = [.. StepKeys.Order(Steps, Order).Select(place => Steps[place])];
            return Task.CompletedTask;
        });
        return await ShowAsync(rule);
    }

    /// <summary>The page once more, with what was typed.</summary>
    private async Task<IActionResult> ShowAsync(string rule)
    {
        await LoadAsync(rule, fill: false);
        await DrawAsync();
        return Page();
    }

    private async Task LoadAsync(string rule, bool fill)
    {
        Here = "/rules/" + rule;
        if (Number(rule) is not { } id)
        {
            return;
        }

        var view = await rules.GetAsync(Person, id, Ct);
        (Stored, Uses) = (view.Name, view.Uses);
        if (fill)
        {
            (Name, Stage, Description, Steps, TestValues, TargetId) = (view.Name, view.Stage, view.Description, view.Content.Steps ?? [], view.TestValues, view.TargetId);
            await FillAsync(view.Content.Row);
        }

        Version = fill || Newer ? view.Version : Version;
    }

    private async Task DrawAsync()
    {
        var content = new RuleContent(Steps);
        Document = EngineJson.Write(content);
        if (Stage.IsForRows())
        {
            await DrawRuleAsync();
            return;
        }

        try
        {
            Probed = RuleService.Probe(Person, Stage, content, TestValues);
        }
        catch (RuleException ex)
        {
            Problem = T(ex.Key, [.. ex.Values]);
        }

        Line = Math.Clamp(Line, 0, Math.Max(0, Probed.Count - 1));
        var shown = Probed.ElementAtOrDefault(Line);
        Chain = new Chain(shown is null ? (Outcome?)null : new Outcome(Value.Of(shown.Before)), [.. Steps.Zip(StepKeys.Of(Steps)).Select((one, place) => new ChainLink(one.Second, one.First, EngineText.Line(PageTexts.Language, Shown(one.First)), shown?.Steps[place]))], Here);
    }

    private void Add(Step step)
    {
        Steps = StepCatalog.Add(Steps, step);
        Cursor = IdOf(Steps.Index().First(one => ReferenceEquals(one.Item, step)).Index);
    }

    private static string IdOf(int place) => place >= 0 ? $"step-{place}" : NewStep;

    /// <summary>Where the step is that somebody changes. The steps travel with the page, so nobody else can have taken it away.</summary>
    private int Place => StepKeys.Of(Steps).Contains(At) ? StepKeys.Find(Steps, At) : throw new NotFoundException();

    /// <summary>A rule belongs to no field, so a number typed into it has to mean the same for everybody.</summary>
    private static Step Meant(Step step) => TypedValue.Store(step, null, PageTexts.Language);

    private static Step Shown(Step step) => TypedValue.Show(step, null, PageTexts.Language);

    private StepInput Typed() => Input with { From = From, To = To };

    private void AskAgain() => Ask(StepCatalog.Find(Offer) ?? throw new NotFoundException(), Typed());

    private void Ask(StepOffer offer, StepInput input)
    {
        var (tried, problem) = ((IReadOnlyList<TriedValue>)[], (string?)null);
        try
        {
            tried = RuleService.Try(Person, Stage, new RuleContent(Steps), Meant(input.Read(PageTexts.Language)), At is null ? null : Place, Line, TestValues);
        }
        catch (RuleException ex)
        {
            problem = ex.OnlyMissing || !ModelState.IsValid ? null : T(ex.Key, [.. ex.Values]); // a field that was refused says it itself
        }

        Dialog = new StepForm(offer, input, At, tried, problem, Here, FormId);
    }

    private static long? Number(string rule) => rule == New ? null : long.TryParse(rule, out var number) ? number : throw new NotFoundException();
}
