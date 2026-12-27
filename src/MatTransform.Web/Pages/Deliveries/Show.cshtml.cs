using MatTransform.Core.Deliveries;
using MatTransform.Core.Log;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Deliveries;

/// <summary>One delivery. What it shows depends on where the delivery stands.</summary>
[SignedIn]
public sealed class ShowModel(DeliveryService deliveries) : PersonPage
{
    private const int FirstColumns = 15;

    public DeliveryView Delivery { get; private set; } = null!;

    /// <summary>The columns that were found, at first only so many that the page stays short.</summary>
    public IReadOnlyList<FoundColumn> Columns { get; private set; } = [];

    /// <summary>There are so many that they scroll in a frame of their own.</summary>
    public bool ShowsAll { get; private set; }

    public string Here => $"/deliveries/{Delivery.Id}";

    public bool MayWork => Person.Can(Right.Deliver);

    public bool MayEdit => MayWork && Person.Can(Right.EditProfiles);

    /// <summary>A profile that was begun with it would go too.</summary>
    public bool MayDelete => Delivery.State switch
    {
        DeliveryState.Reading => false,
        DeliveryState.Drafting => MayEdit,
        _ => MayWork,
    };

    /// <param name="go">Whoever has just imported the file goes on with it as soon as it is read.</param>
    public async Task<IActionResult> OnGetAsync(long id, bool all, string? go)
    {
        await LoadAsync(id, all);
        return go is not null && MayEdit && Delivery.State == DeliveryState.Choosing ? Redirect($"/import/{id}") : Page();
    }

    public async Task<IActionResult> OnPostRetryAsync(long id)
    {
        if (await TryAsync(() => deliveries.RetryAsync(Person, id, Ct)))
        {
            return Redirect($"/deliveries/{id}");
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

    private async Task LoadAsync(long id, bool all)
    {
        Delivery = await deliveries.GetAsync(Person, id, Ct);
        var found = Delivery.Found?.Columns ?? [];
        ShowsAll = all && found.Count > FirstColumns;
        Columns = all ? found : [.. found.Take(FirstColumns)];
    }
}
