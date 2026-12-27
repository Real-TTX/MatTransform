using MatTransform.Core.Bench;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Core.Rules;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Infrastructure.Workbench;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Workbench;

/// <summary>
/// The workbench: here a price list learns where its columns go. Every change is stored at once, and the answer to it is the place where somebody is, drawn anew. js/parts.js exchanges what is
/// different in it.
/// </summary>
[Needs(Right.EditProfiles)]
[RequestSizeLimit(Limits.RuleRequest)]
public sealed class IndexModel(WorkbenchService bench) : PersonPage
{
    private const string FormId = "bench";
    private const string NewStep = "step-new";

    [BindProperty(SupportsGet = true)]
    public long Draft { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Station { get; set; }

    /// <summary>The key of the field, or "all" for what all fields share.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Field { get; set; }

    [BindProperty(SupportsGet = true)]
    public int? Row { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Shape { get; set; }

    /// <summary>The state of the draft that the person has seen.</summary>
    [BindProperty]
    public int Revision { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    /// <summary>How the file is read. Its fields have the name in front, because some of a step are called the same.</summary>
    [BindProperty(Name = "File")]
    public ReadingInput Reading { get; set; } = new();

    /// <summary>The column of the field.</summary>
    [BindProperty]
    public string? Source { get; set; }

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

    /// <summary>The place of the step that somebody changes.</summary>
    [BindProperty]
    public int? At { get; set; }

    /// <summary>The old places of the steps in their new order.</summary>
    [BindProperty]
    public List<int> Order { get; set; } = [];

    public BenchView View { get; private set; } = null!;

    /// <summary>Only filled where one can be chosen.</summary>
    public IReadOnlyList<TargetChoice> Targets { get; private set; } = [];

    public StepChoice? Catalog { get; private set; }

    public StepForm? Dialog { get; private set; }

    /// <summary>The id of the button that has the cursor once the dialog is closed.</summary>
    public string Cursor { get; private set; } = NewStep;

    /// <summary>The address of the place without its row: that one stands in the form.</summary>
    public string Here => $"/workbench/{Draft}{(View.Place with { Row = null, Shape = null }).Address}";

    /// <summary>Only the page itself is asked for, without the frame around it.</summary>
    public bool IsPart => Request.Headers.ContainsKey("X-Parts");

    private BenchPlace Place => BenchPlace.Of(Station, Field, Row, Shape);

    public string AddressOf(BenchPlace place) => $"/workbench/{Draft}{place.Address}";

    public Task<IActionResult> OnGetAsync() => ShowAsync();

    /// <summary>The same as soon as more is known.</summary>
    public async Task<IActionResult> OnGetNumbersAsync(bool open)
    {
        View = await bench.NumbersAsync(Person, Draft, Place, open, Ct);
        return await DrawnAsync();
    }

    public Task<IActionResult> OnPostSupplierAsync() => DoAsync(() => bench.RenameAsync(Person, Draft, Revision, Name, Ct));

    public Task<IActionResult> OnPostTargetAsync() => DoAsync(() => bench.MoveAsync(Person, Draft, Revision, Reading.Target ?? throw new NotFoundException(), Ct));

    public Task<IActionResult> OnPostReadingAsync() => ChangeAsync((content, _) => ProfileEdit.Read(content, Reading.Over(content.Profile.Reading), Reading.Numbers, Reading.Dates));

    public Task<IActionResult> OnPostHeaderAsync() => ChangeAsync((content, _) => ProfileEdit.Read(content, content.Profile.Reading with { HeaderRow = Reading.HeaderRow }, content.Profile.Numbers, content.Profile.Dates));

    public Task<IActionResult> OnPostResetAsync() => DoAsync(() => bench.ResetReadingAsync(Person, Draft, Revision, Ct));

    public Task<IActionResult> OnPostColumnAsync()
    {
        Shape = null; // the spellings of the old column
        return DoAsync(() => bench.SetColumnAsync(Person, Draft, Revision, Demanded(), string.IsNullOrEmpty(Source) ? null : Source, Ct));
    }

    public Task<IActionResult> OnPostReachAsync(bool all) => ChangeAsync((content, _) => ProfileEdit.Reach(content, all));

    public Task<IActionResult> OnPostHereAsync(string shared) => ChangeAsync((content, _) => ProfileEdit.SwitchHere(content, Demanded(), shared));

    public Task<IActionResult> OnPostSwitchAsync() => ChangeAsync((content, _) => ProfileEdit.SwitchStep(content, Demanded(), DemandedStep()));

    public Task<IActionResult> OnPostSortAsync() => ChangeAsync((content, _) => ProfileEdit.SortSteps(content, Demanded(), Order));

    public Task<IActionResult> OnPostRemoveAsync()
    {
        Cursor = $"step-{At}";
        return ChangeAsync((content, _) => ProfileEdit.RemoveStep(content, Demanded(), DemandedStep()));
    }

    public async Task<IActionResult> OnPostCatalogAsync()
    {
        var page = await ShowAsync();
        Catalog = new StepChoice([.. StepCatalog.For(Stage, inFile: true).Where(offer => offer.Step is not SavedSteps || RuleChoices().Count > 0)], Here, FormId);
        return page;
    }

    /// <summary>A step without settings is there at once, the others ask for them first.</summary>
    public async Task<IActionResult> OnPostChooseAsync()
    {
        var offer = Offered();
        if (offer.Ready)
        {
            return await AddAsync(offer.Step);
        }

        var page = await ShowAsync();
        await AskAsync(offer, StepInput.Of(PageTexts.Language, offer.Step), null, View.Draft.Revision);
        return page;
    }

    public async Task<IActionResult> OnPostOpenAsync()
    {
        var page = await ShowAsync();
        if (Revision != View.Draft.Revision)
        {
            AddError(null, T("Page.Conflict")); // the step at this place may be another one by now
            return page;
        }

        var step = ProfileEdit.StepsOf(View.Content, View.Place.Field!).ElementAtOrDefault(At ?? -1) ?? throw new NotFoundException();
        Cursor = $"step-{At}";
        await AskAsync(StepCatalog.Of(step), StepInput.Of(PageTexts.Language, TypedValue.Show(step, TypeOf(View), PageTexts.Language)), At, Revision);
        return page;
    }

    /// <summary>What the step makes of values from the file, with the settings that are typed right now.</summary>
    public async Task<IActionResult> OnPostTryAsync()
    {
        var page = await ShowAsync();
        await AskAsync(Offered(), Typed(), At, Revision);
        return page;
    }

    public async Task<IActionResult> OnPostPutAsync()
    {
        if (At is null)
        {
            if (await StepAsync() is { } added)
            {
                return await AddAsync(added);
            }
        }
        else if (await StepAsync() is { } changed)
        {
            Cursor = $"step-{At}";
            return await ChangeAsync((content, fields) => ProfileEdit.ChangeStep(content, Demanded(), DemandedStep(), TypedValue.Store(changed, TypeOf(fields), PageTexts.Language)));
        }

        var page = await ShowAsync();
        await AskAsync(Offered(), Typed(), At, Revision);
        return page;
    }

    private RuleStage Stage => Field == ProfileEdit.All ? RuleStage.Shared : RuleStage.Field;

    private Task<IActionResult> AddAsync(Step step) => ChangeAsync((content, fields) =>
    {
        var changed = ProfileEdit.AddStep(content, Demanded(), TypedValue.Store(step, TypeOf(fields), PageTexts.Language), out var at);
        Cursor = $"step-{at}";
        return changed;
    });

    /// <summary>The step as it was typed; nothing when something is missing, and then the message stands at its field.</summary>
    private async Task<Step?> StepAsync()
    {
        Step? step = null;
        await TryAsync(() =>
        {
            step = Typed().Read(PageTexts.Language);
            return Task.CompletedTask;
        });
        return step;
    }

    private Task<IActionResult> ChangeAsync(Func<ProfileContent, FieldList, ProfileContent> change) => DoAsync(() => bench.ChangeAsync(Person, Draft, Revision, change, Ct));

    private async Task<IActionResult> DoAsync(Func<Task> change)
    {
        if (await TryAsync(change))
        {
            ModelState.Clear(); // the fields would prefer what was typed
        }

        return await ShowAsync();
    }

    private async Task<IActionResult> ShowAsync()
    {
        View = await bench.ViewAsync(Person, Draft, Place, Ct);
        return await DrawnAsync();
    }

    private async Task<IActionResult> DrawnAsync()
    {
        Targets = View.Reading is null ? [] : await bench.TargetsAsync(Person, Ct);
        return Page();
    }

    private async Task AskAsync(StepOffer offer, StepInput input, int? at, int revision)
    {
        var (tried, problem) = ((IReadOnlyList<TriedValue>)[], (string?)null);
        try
        {
            var step = input.Read(PageTexts.Language);
            tried = await bench.TryStepAsync(Person, Draft, View.Place.Field!, View.Place.Row, (content, fields) =>
            {
                var stored = TypedValue.Store(step, TypeOf(fields), PageTexts.Language) with { Off = false };
                return at is { } place ? (ProfileEdit.ChangeStep(content, View.Place.Field!, place, stored), place) : (ProfileEdit.AddStep(content, View.Place.Field!, stored, out var last), last);
            }, Ct);
        }
        catch (RuleException ex)
        {
            problem = ex.OnlyMissing || !ModelState.IsValid ? null : T(ex.Key, [.. ex.Values]); // a field that was refused says it itself
        }

        Dialog = new StepForm(offer, input, at, tried, problem, Here, FormId)
        {
            Columns = [new Choice("", ""), .. View.Columns.Select(BenchText.Choice)],
            Rules = [new Choice("", ""), .. RuleChoices()],
            Revision = revision,
        };
    }

    private IReadOnlyList<Choice> RuleChoices() => [.. View.Rules.Where(rule => Stage == RuleStage.Field || rule.Value.Stage == RuleStage.Shared).Select(rule => new Choice(rule.Key, rule.Value.Name)).OrderBy(rule => rule.Label, StringComparer.CurrentCultureIgnoreCase)];

    private StepOffer Offered() => StepCatalog.Find(Offer, inFile: true) ?? throw new NotFoundException();

    private StepInput Typed() => Input with { From = From, To = To };

    private string Demanded() => Field ?? throw new NotFoundException();

    private int DemandedStep() => At ?? throw new NotFoundException();

    private FieldType TypeOf(FieldList fields) => Field is { } key && fields.Find(key) is { } row ? row.Field.Type : FieldType.Text;

    private static FieldType TypeOf(BenchView view) => view.Field?.Mark.Row.Field.Type ?? FieldType.Text;
}
