using MatTransform.Core.Deliveries;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Deliveries;

/// <summary>The rows that stay out, as the file has them, each with the reason. So nobody has to put a list out to see what is missing in it.</summary>
[SignedIn]
public sealed class RowsModel(ResultService results, DeliveryService deliveries) : PersonPage
{
    public long Id { get; private set; }

    public string FileName { get; private set; } = "";

    /// <summary>The first of them.</summary>
    public HeldRows Held { get; private set; } = HeldRows.None;

    public int All { get; private set; }

    /// <summary>The table with all of them.</summary>
    public OutputFile? Whole { get; private set; }

    /// <summary>The names of the fields.</summary>
    public IReadOnlyDictionary<string, string> Names { get; private set; } = new Dictionary<string, string>();

    /// <summary>Whoever may change the profile gets from the reason to the field.</summary>
    public bool MayOpen { get; private set; }

    public async Task<IActionResult> OnGetAsync(long id)
    {
        var result = await results.GetAsync(Person, id, Ct);
        if (result.Shown is not { Held.Rows.Count: > 0 } run)
        {
            return Redirect($"/deliveries/{id}");
        }

        var delivery = await deliveries.GetAsync(Person, id, Ct);
        (Id, FileName, Held, All, Whole) = (id, delivery.FileName, run.Held, run.HeldBack, result.Rest);
        Names = run.Input.Fields.ToDictionary(field => field.Id, field => field.Name);
        MayOpen = Person.Can(Right.Deliver) && Person.Can(Right.EditProfiles) && delivery.ProfileId is not null && DeliveryStates.Calculable.Contains(delivery.State);
        return Page();
    }
}
