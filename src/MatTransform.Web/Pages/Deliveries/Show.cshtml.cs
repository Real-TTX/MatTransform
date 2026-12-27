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

    public Task OnGetAsync(long id, bool all) => LoadAsync(id, all);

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
