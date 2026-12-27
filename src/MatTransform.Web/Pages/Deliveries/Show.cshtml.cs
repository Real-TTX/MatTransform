using MatTransform.Core.Deliveries;
using MatTransform.Core.Log;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Infrastructure.Workbench;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Deliveries;

/// <summary>One delivery. What it shows depends on where the delivery stands.</summary>
[SignedIn]
public sealed class ShowModel(DeliveryService deliveries, ResultService results, OrderService orders, DraftOpener opener) : PersonPage
{
    public const int FirstHints = 8;
    private const int FirstColumns = 15;

    /// <summary>The keys of the files that somebody wants.</summary>
    [BindProperty]
    public List<string> Outputs { get; set; } = [];

    public DeliveryResult Result { get; private set; } = null!;

    public DeliveryView Delivery { get; private set; } = null!;

    /// <summary>The columns that were found, at first only so many that the page stays short.</summary>
    public IReadOnlyList<FoundColumn> Columns { get; private set; } = [];

    /// <summary>There are so many that they scroll in a frame of their own.</summary>
    public bool ShowsAll { get; private set; }

    public string Here => $"/deliveries/{Delivery.Id}";

    public bool MayWork => Person.Can(Right.Deliver);

    public bool MayEdit => MayWork && Person.Can(Right.EditProfiles);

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
        return go is not null && MayEdit && Delivery.State == DeliveryState.Choosing ? Redirect($"/import/{id}") : Page();
    }

    public Task<IActionResult> OnPostRetryAsync(long id) => DoAsync(id, () => deliveries.RetryAsync(Person, id, Ct));

    /// <param name="run">The result that the page has shown.</param>
    public Task<IActionResult> OnPostPutOutAsync(long id, long run) => DoAsync(id, () => orders.PutOutAsync(Person, id, run, Outputs, Ct));

    /// <summary>Opens its profile in the workbench, with this list.</summary>
    public async Task<IActionResult> OnPostOpenAsync(long id)
    {
        var draft = 0L;
        var page = await DoAsync(id, async () => draft = await opener.OpenAsync(Person, id, Ct));
        return draft == 0 ? page : Redirect($"/workbench/{draft}/fields");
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
        return draft.Wrong switch
        {
            null => T("Delivery.Mapped", draft.Supplier, draft.Filled, draft.Fields),
            0 => T("Delivery.Mapped.Good", draft.Supplier, draft.Filled, draft.Fields),
            1 => T("Delivery.Mapped.Wrong.One", draft.Supplier, draft.Filled, draft.Fields),
            var wrong => T("Delivery.Mapped.Wrong", draft.Supplier, draft.Filled, draft.Fields, wrong),
        };
    }

    /// <summary>The class of a line in the history; what went well is the usual and has none.</summary>
    public static string? Look(Severity level) => level switch
    {
        Severity.Error => "mat-timeline__error",
        Severity.Warning => "mat-timeline__warn",
        _ => null,
    };

    /// <summary>What stands in the list of the hints. What stops everything stands above, and the rest at the button.</summary>
    public static bool IsHint(CheckReason reason)
    {
        ArgumentNullException.ThrowIfNull(reason);
        return reason.Code is CheckCode.FieldsGone or CheckCode.DamagedCharacters;
    }

    /// <summary>All files at first. After that those of the last time.</summary>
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
        var found = Delivery.Found?.Columns ?? [];
        ShowsAll = all && (found.Count > FirstColumns || Result.Run is not null);
        Columns = all ? found : [.. found.Take(FirstColumns)];
    }
}
