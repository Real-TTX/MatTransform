using MatTransform.Core.Bench;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Core.Rules;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Infrastructure.Profiles;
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
public sealed partial class IndexModel(WorkbenchService bench, ProfileStart starts, ProfileSaver saver, DraftOpener opener) : PersonPage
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

    /// <summary>The key of the step that somebody changes.</summary>
    [BindProperty]
    public string? At { get; set; }

    /// <summary>The keys of the steps in their new order.</summary>
    [BindProperty]
    public List<string> Order { get; set; } = [];

    public BenchView View { get; private set; } = null!;

    /// <summary>Only filled where one can be chosen.</summary>
    public IReadOnlyList<TargetChoice> Targets { get; private set; } = [];

    public StepChoice? Catalog { get; private set; }

    public StepForm? Dialog { get; private set; }

    /// <summary>The profile that has the name already which somebody has typed.</summary>
    public long? Taken { get; private set; }

    /// <summary>A change was sent twice, because the answer to the first one got lost: whether it was stored shows the page.</summary>
    public bool WasLost { get; private set; }

    public bool HasDialog => Dialog is not null || RowDialog is not null || Keeping is not null;

    /// <summary>The last change was not stored: whoever wanted to go on after it stays here.</summary>
    public bool IsRefused => WasLost || Newer || !ModelState.IsValid;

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

    public async Task<IActionResult> OnPostSupplierAsync()
    {
        var page = await DoAsync(() => bench.RenameAsync(Person, Draft, Revision, Name, Ct));
        Taken = ModelState.IsValid ? null : (await starts.FindAsync(Person, Name, Ct)).Draft is { } other && other != Draft ? other : null;
        return page;
    }

    public Task<IActionResult> OnPostTargetAsync() => DoAsync(() => bench.MoveAsync(Person, Draft, Revision, Reading.Target ?? throw new NotFoundException(), Ct));

    public Task<IActionResult> OnPostReadingAsync() => ReadAsync(content => ProfileEdit.Read(content, Reading.Over(content.Profile.Reading), Reading.Numbers, Reading.Dates));

    /// <summary>The number of a row means nothing in another sheet.</summary>
    public Task<IActionResult> OnPostHeaderAsync() => ReadAsync(content => (Reading.Seen ?? "") == ReadingInput.SeenOf(content.Profile.Reading)
        ? ProfileEdit.Read(content, content.Profile.Reading with { HeaderRow = Reading.HeaderRow }, content.Profile.Numbers, content.Profile.Dates)
        : throw new ConflictException());

    /// <summary>The right sheet is read, and the others do not matter.</summary>
    public Task<IActionResult> OnPostListAsync() => DoAsync(() => bench.ConfirmListAsync(Person, Draft, Revision, Ct));

    public Task<IActionResult> OnPostResetAsync() => DoAsync(() => bench.ResetReadingAsync(Person, Draft, Revision, Ct));

    public Task<IActionResult> OnPostColumnAsync()
    {
        Shape = null; // the spellings of the old column
        return DoAsync(() => bench.SetColumnAsync(Person, Draft, Revision, Field ?? throw new NotFoundException(), string.IsNullOrEmpty(Source) ? null : Source, Ct));
    }

    public Task<IActionResult> OnPostReachAsync(bool all) => ChangeAsync((content, _) => ProfileEdit.Reach(content, all));

    public Task<IActionResult> OnPostHereAsync(string shared) => ChangeAsync((content, fields) => ProfileEdit.SwitchHere(content, Demanded(fields), shared));

    /// <summary>The target has lost a field, and the person has read it.</summary>
    public Task<IActionResult> OnPostForgetAsync(string gone) => ChangeAsync((content, fields) => fields.Find(gone) is null ? ProfileEdit.Forget(content, gone) : throw new NotFoundException());

    public Task<IActionResult> OnPostSwitchAsync() => ChangeAsync((content, fields) => ProfileEdit.SwitchStep(content, Demanded(fields), At));

    public Task<IActionResult> OnPostSortAsync() => ChangeAsync((content, fields) => ProfileEdit.SortSteps(content, Demanded(fields), Order));

    public Task<IActionResult> OnPostRemoveAsync() => ChangeAsync((content, fields) =>
    {
        var steps = ProfileEdit.StepsOf(content, Demanded(fields));
        Cursor = steps.Count < 2 ? NewStep : $"step-{Math.Min(StepKeys.Find(steps, At), steps.Count - 2)}"; // the next one, or the last one that is left
        return ProfileEdit.RemoveStep(content, Field!, At);
    });

    public async Task<IActionResult> OnPostCatalogAsync()
    {
        var page = await ShowFieldAsync();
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

        var page = await ShowFieldAsync();
        await AskAsync(offer, StepInput.Of(PageTexts.Language, offer.Step), null);
        return page;
    }

    public async Task<IActionResult> OnPostOpenAsync()
    {
        var page = await ShowFieldAsync();
        if (StepAt(At) is { } step)
        {
            await AskAsync(StepCatalog.Of(step), FormOf(step), At);
        }
        else
        {
            AddError(null, T("Page.Conflict"));
        }

        return page;
    }

    /// <summary>Does what was offered for an error. A step that still needs an answer is opened, filled in as far as possible.</summary>
    public async Task<IActionResult> OnPostAdviseAsync(string advice)
    {
        var page = await ShowFieldAsync();
        var chosen = View.Field?.Findings.SelectMany(finding => finding.Advice).FirstOrDefault(one => one.Id == advice);
        if (chosen is { Solves: true })
        {
            page = await ChangeAsync((content, _) => chosen.Apply(content, View.Place.Field!));
            Said = chosen.Rule is null || IsRefused ? null : T("Bench.Solved.Rule");
            Cursor = chosen.Step is { } added && StepKeys.Of(Steps).ToList().IndexOf(StepKeys.Of([added])[0]) is var at and >= 0 ? $"step-{at}" : NewStep;
            return page;
        }

        if (chosen is null && IsAgain)
        {
            WasLost = true; // it has been stored the first time
        }

        if (chosen is { Step: { } step })
        {
            await AskAsync(StepCatalog.Of(step), FormOf(step), chosen.At);
        }

        return page; // without the error there is nothing to do any more
    }

    /// <summary>What the step makes of values from the file, with the settings that are typed right now.</summary>
    public async Task<IActionResult> OnPostTryAsync()
    {
        var page = await ShowFieldAsync();
        await AskAsync(Offered(), Typed(), At);
        return page;
    }

    /// <summary>What is refused stays open with everything that was typed.</summary>
    public async Task<IActionResult> OnPostPutAsync()
    {
        var typed = await StepAsync();
        if (typed is not null && await TryAsync(() => bench.ChangeAsync(Person, Draft, Revision, (content, fields) => Put(content, fields, typed), Ct), keepTyped: true))
        {
            ModelState.Clear();
            return await ShowAsync();
        }

        var page = await ShowFieldAsync();
        if (Newer && IsAgain && StepKeys.Of([TypedValue.Store(typed!, TypeOf(View), PageTexts.Language)]).Intersect(StepKeys.Of(Steps)).Any())
        {
            WasLost = true; // it has been stored the first time
            return page;
        }

        await AskAsync(Offered(), Typed(), At, Newer ? T("Page.Conflict") : string.Join(' ', ModelState[""]?.Errors.Select(error => error.ErrorMessage) ?? []));
        return page;
    }

    private RuleStage Stage => Field == ProfileEdit.All ? RuleStage.Shared : RuleStage.Field;

    private IReadOnlyList<Step> Steps => ProfileEdit.StepsOf(View.Content, View.Place.Field!);

    /// <summary>The browser has sent the same change before and got no answer.</summary>
    private bool IsAgain => Request.Headers.ContainsKey("X-Again");

    private Task<IActionResult> AddAsync(Step step) => ChangeAsync((content, fields) => Put(content, fields, step));

    /// <summary>Adds the step, or puts it in the place of the one that was open.</summary>
    private ProfileContent Put(ProfileContent content, FieldList fields, Step step)
    {
        var stored = TypedValue.Store(step, TypeOf(fields), PageTexts.Language);
        var changed = At is null ? ProfileEdit.AddStep(content, Demanded(fields), stored, out var at) : ProfileEdit.ChangeStep(content, Demanded(fields), At, stored, out at);
        Cursor = $"step-{at}";
        return changed;
    }

    private Step? StepAt(string? key) => StepKeys.Of(Steps).Index().Where(one => one.Item == key).Select(one => Steps[one.Index]).FirstOrDefault();

    private StepInput FormOf(Step step) => StepInput.Of(PageTexts.Language, TypedValue.Show(step, TypeOf(View), PageTexts.Language));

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

    private Task<IActionResult> ReadAsync(Func<ProfileContent, ProfileContent> change) => DoAsync(() => bench.ReadAsync(Person, Draft, Revision, change, Ct));

    private async Task<IActionResult> DoAsync(Func<Task> change)
    {
        WasLost = !await TryAsync(change) && Overtaken && IsAgain;
        if (WasLost || !Overtaken && ModelState.IsValid)
        {
            ModelState.Clear(); // the fields would prefer what was typed
        }

        return await ShowAsync();
    }

    /// <summary>The place with the field of the request, for a dialog above it.</summary>
    private async Task<IActionResult> ShowFieldAsync()
    {
        var page = Place.Field is null ? throw new NotFoundException() : await ShowAsync();
        return View.Place.Field == Field ? page : throw new NotFoundException();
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

    /// <param name="at">The key of the step it is about; nothing for a new one.</param>
    /// <param name="note">Why it was not stored.</param>
    private async Task AskAsync(StepOffer offer, StepInput input, string? at, string? note = null)
    {
        var (tried, problem) = ((IReadOnlyList<TriedValue>)[], (string?)null);
        if (at is not null && StepAt(at) is null)
        {
            (at, note) = (null, T("Bench.StepGone")); // somebody else has removed or changed it
        }

        Cursor = at is null ? NewStep : $"step-{StepKeys.Find(Steps, at)}";
        try
        {
            var step = input.Read(PageTexts.Language);
            tried = await bench.TryStepAsync(Person, Draft, View.Place.Field!, View.Place.Row, (content, fields) =>
            {
                var stored = TypedValue.Store(step, TypeOf(fields), PageTexts.Language) with { Off = false };
                var changed = at is null ? ProfileEdit.AddStep(content, View.Place.Field!, stored, out var place) : ProfileEdit.ChangeStep(content, View.Place.Field!, at, stored, out place);
                return (changed, place);
            }, Ct);
        }
        catch (RuleException ex)
        {
            problem = ex.OnlyMissing || !ModelState.IsValid ? null : T(ex.Key, [.. ex.Values]); // a field that was refused says it itself
        }

        Dialog = new StepForm(offer, input, at, tried, problem, Here, FormId)
        {
            Columns = [.. View.Columns.Select(BenchText.Choice)],
            Rules = RuleChoices(),
            Note = note,
        };
    }

    private IReadOnlyList<Choice> RuleChoices() => [.. View.Rules.Where(rule => Stage == RuleStage.Field || rule.Value.Stage == RuleStage.Shared).Select(rule => new Choice(rule.Key, rule.Value.Name)).OrderBy(rule => rule.Label, StringComparer.CurrentCultureIgnoreCase)];

    private StepOffer Offered() => StepCatalog.Find(Offer, inFile: true) ?? throw new NotFoundException();

    private StepInput Typed() => Input with { From = From, To = To };

    private string Demanded(FieldList fields) => Field == ProfileEdit.All || fields.Find(Field) is not null ? Field! : throw new NotFoundException();

    /// <summary>Nothing for the steps that all fields share.</summary>
    private FieldType? TypeOf(FieldList fields) => fields.Find(Field)?.Field.Type;

    private static FieldType? TypeOf(BenchView view) => view.Field?.Mark.Row.Field.Type;
}
