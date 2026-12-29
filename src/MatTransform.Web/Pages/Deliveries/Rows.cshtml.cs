using MatTransform.Core.Deliveries;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Deliveries;

/// <summary>The rows that stay out, as the file has them, each with what is wrong or with the rule. So nobody has to put a list out to see what is missing in it.</summary>
[SignedIn]
public sealed class RowsModel(ResultService results, DeliveryService deliveries) : PersonPage
{
    public long Id { get; private set; }

    public string FileName { get; private set; } = "";

    public DeliveryRun Run { get; private set; } = null!;

    /// <summary>Those that a rule leaves out, and not those with an error.</summary>
    public bool ShowsLeft { get; private set; }

    public bool HasBoth => Run.Held is { Rows.Count: > 0, Left.Count: > 0 };

    /// <summary>The first of them.</summary>
    public IReadOnlyList<HeldRow> Rows => ShowsLeft ? Run.Held.Left! : Run.Held.Rows;

    public int All => ShowsLeft ? Run.Dropped : Run.HeldBack;

    public bool IsCut => Rows.Count < All;

    /// <summary>The table with all that have an error.</summary>
    public OutputFile? Whole { get; private set; }

    /// <summary>The names of the fields.</summary>
    public IReadOnlyDictionary<string, string> Names { get; private set; } = new Dictionary<string, string>();

    /// <summary>Whoever may change the profile gets from the reason to the field.</summary>
    public bool MayOpen { get; private set; }

    public async Task<IActionResult> OnGetAsync(long id, bool left)
    {
        var result = await results.GetAsync(Person, id, Ct);
        if (result.Shown is not { } run || (run.Held.Rows.Count == 0 && run.Held.Left is null))
        {
            return Redirect($"/deliveries/{id}");
        }

        var delivery = await deliveries.GetAsync(Person, id, Ct);
        (Id, FileName, Run) = (id, delivery.FileName, run);
        ShowsLeft = run.Held.Left is not null && (left || run.Held.Rows.Count == 0);
        Whole = ShowsLeft || result.Rest is not { } rest || result.Gone.Contains(rest.Id) ? null : rest;
        Names = run.Input.Fields.ToDictionary(field => field.Id, field => field.Name);
        MayOpen = Person.Can(Right.Deliver) && Person.Can(Right.EditProfiles) && delivery.ProfileId is not null && DeliveryStates.Calculable.Contains(delivery.State);
        return Page();
    }
}
