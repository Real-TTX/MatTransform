using MatTransform.Core.Deliveries;
using MatTransform.Core.Log;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Infrastructure.Workbench;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Deliveries;

/// <summary>One delivery. What it shows depends on where the delivery stands.</summary>
[SignedIn]
public sealed class ShowModel(DeliveryService deliveries, ResultService results, OrderService orders, QuestionService questions, OtherProfile others, DraftOpener opener) : PersonPage
{
    public const int FirstHints = 8;
    private const int FirstColumns = 15;

    /// <summary>The keys of the files that somebody wants.</summary>
    [BindProperty]
    public List<string> Outputs { get; set; } = [];

    /// <summary>Where somebody wants to go in the workbench, see <see cref="WorkPlace"/>.</summary>
    [BindProperty]
    public string? Place { get; set; }

    /// <summary>What becomes of changes from another list, once the person was asked.</summary>
    [BindProperty]
    public bool? Keep { get; set; }

    /// <summary>There are such changes, and the person has to say something.</summary>
    public OpenedDraft? Asking { get; private set; }

    public DeliveryResult Result { get; private set; } = null!;

    public DeliveryView Delivery { get; private set; } = null!;

    /// <summary>The columns that were found, at first only so many that the page stays short.</summary>
    public IReadOnlyList<FoundColumn> Columns { get; private set; } = [];

    /// <summary>There are so many that they scroll in a frame of their own.</summary>
    public bool ShowsAll { get; private set; }

    /// <summary>What is asked about its columns.</summary>
    public IReadOnlyList<ColumnQuestion> Questions { get; private set; } = [];

    /// <summary>The list differs from the last one, and still somebody wants it out.</summary>
    public bool IsOdd => Result.Run?.Reasons.Any(reason => reason.IsOdd) == true;

    public string Here => $"/deliveries/{Delivery.Id}";

    public bool MayWork => Person.Can(Right.Deliver);

    public bool MayEdit => MayWork && Person.Can(Right.EditProfiles);

    /// <summary>There is something to choose from, also for somebody who may not make a new profile.</summary>
    public bool MayChoose => MayWork && Delivery.HasChoice;

    /// <summary>The profile is there and can be changed with this list.</summary>
    public bool MayOpen => MayEdit && Delivery.ProfileId is not null && DeliveryStates.Calculable.Contains(Delivery.State);

    /// <summary>What the page looks like now, as long as something is going on.</summary>
    public string? Again => DeliveryStates.Busy.Contains(Delivery.State) ? $"{Delivery.State} {Result.Progress?.File} {Result.Progress?.Done}".TrimEnd() : null;

    /// <summary>What is wrong with the chosen files.</summary>
    public string? OutputError => ModelState[nameof(Outputs)]?.Errors.FirstOrDefault()?.ErrorMessage;

    /// <summary>A profile that was begun with it would go too.</summary>
    public bool MayDelete => Delivery.State switch
    {
        DeliveryState.Reading or DeliveryState.Calculating => false,
        DeliveryState.Drafting => MayEdit,
        _ => MayWork,
    };

    /// <param name="go">Whoever has just imported the file goes on with it as soon as it is read.</param>
    public async Task<IActionResult> OnGetAsync(long id, bool all, string? go)
    {
        await LoadAsync(id, all);
        return go is not null && (MayEdit || MayChoose) && Delivery.State == DeliveryState.Choosing ? Redirect($"/import/{id}") : Page();
    }

    public Task<IActionResult> OnPostRetryAsync(long id) => DoAsync(id, () => deliveries.RetryAsync(Person, id, Ct));

    /// <param name="run">The result that the page has shown.</param>
    public Task<IActionResult> OnPostPutOutAsync(long id, long run) => DoAsync(id, () => orders.PutOutAsync(Person, id, run, Outputs, Ct));

    /// <param name="run">The result that the page has shown.</param>
    public Task<IActionResult> OnPostCalculateAsync(long id, long run) => DoAsync(id, () => orders.CalculateAgainAsync(Person, id, run, Ct));

    /// <summary>The files that have gone out are right after all.</summary>
    public Task<IActionResult> OnPostKeepAsync(long id) => DoAsync(id, () => others.KeepWrittenAsync(Person, id, Ct));

    /// <summary>Opens its profile in the workbench, with this list.</summary>
    public async Task<IActionResult> OnPostOpenAsync(long id)
    {
        OpenedDraft? opened = null;
        if (await TryAsync(async () => opened = await opener.OpenAsync(Person, id, Keep, Ct)) && opened is { IsAsking: false })
        {
            return Redirect($"/workbench/{opened.Id}/{WorkPlace.Read(Place)}");
        }

        Asking = opened;
        await LoadAsync(id, all: false);
        return Page();
    }

    /// <summary>It was the wrong supplier: the list goes back to where one is chosen.</summary>
    public async Task<IActionResult> OnPostReleaseAsync(long id)
    {
        if (await TryAsync(() => others.ReleaseAsync(Person, id, Ct)))
        {
            return Redirect($"/import/{id}");
        }

        await LoadAsync(id, all: false);
        return Page();
    }

    public async Task<IActionResult> OnPostDeleteAsync(long id)
    {
        if (await TryAsync(() => deliveries.DeleteAsync(Person, id, Ct)))
        {
            Flash(T("Delivery.Deleted"));
            return Redirect("/deliveries");
        }

        await LoadAsync(id, all: false);
        return Page();
    }

    /// <summary>How far the profile is. Without a word about errors as long as they are not known.</summary>
    public static string StateOf(DraftLine draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        return draft.Wrong is > 0 and var wrong ? T("Delivery.Begun.Wrong", draft.Filled, draft.Fields, wrong) : T("Delivery.Begun", draft.Filled, draft.Fields);
    }

    /// <summary>The class of a line in the history; what went well is the usual and has none.</summary>
    public static string? Look(Severity level) => level switch
    {
        Severity.Error => "mat-timeline__error",
        Severity.Warning => "mat-timeline__warn",
        _ => null,
    };

    /// <summary>All files at first. After that those that are there.</summary>
    public bool IsWanted(string output) => !ModelState.IsValid ? Outputs.Contains(output) : Result.Written is null || Result.Files.Any(file => file.OutputKey == output);

    private async Task<IActionResult> DoAsync(long id, Func<Task> change)
    {
        if (await TryAsync(change))
        {
            return Redirect($"/deliveries/{id}");
        }

        await LoadAsync(id, all: false);
        return Page();
    }

    private async Task LoadAsync(long id, bool all)
    {
        Delivery = await deliveries.GetAsync(Person, id, Ct);
        Result = await results.GetAsync(Person, id, Ct);
        Questions = Delivery.State == DeliveryState.Question ? await questions.OpenAsync(id, Ct) : [];
        var found = Delivery.Found?.Columns ?? [];
        ShowsAll = all && (found.Count > FirstColumns || Result.Run is not null);
        Columns = all ? found : [.. found.Take(FirstColumns)];
    }
}
