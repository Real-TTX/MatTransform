using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Infrastructure.Workbench;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Import;

/// <summary>A list is read, and no profile knows it yet: who sends it, and where does it go?</summary>
[Needs(Right.Deliver)]
public sealed class ChooseModel(ProfileStart start, DeliveryService deliveries, WorkbenchService bench) : PersonPage
{
    public ProfileChoice Choice { get; private set; } = null!;

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Target { get; set; }

    /// <summary>The profile that has the name already.</summary>
    public long? Taken { get; private set; }

    public string Here => $"/import/{Choice.Id}";

    public bool MayEdit => Person.Can(Right.EditProfiles);

    public async Task<IActionResult> OnGetAsync(long id)
    {
        if (!await LoadAsync(id))
        {
            return Redirect($"/deliveries/{id}");
        }

        (Name, Target) = (Choice.Supplier, Choice.Targets.Count > 0 ? Choice.Targets[0].Key : null);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(long id)
    {
        var draft = 0L;
        if (await TryAsync(async () => draft = await start.BeginAsync(Person, id, Name, Target, Ct), keepTyped: true))
        {
            return Redirect($"/workbench/{draft}/fields");
        }

        Taken = await bench.FindAsync(Person, Name, Ct);
        return await LoadAsync(id) ? Page() : Redirect($"/deliveries/{id}");
    }

    public async Task<IActionResult> OnPostDiscardAsync(long id)
    {
        if (await TryAsync(() => deliveries.DeleteAsync(Person, id, Ct)))
        {
            return Redirect("/import");
        }

        return await LoadAsync(id) ? Page() : Redirect($"/deliveries/{id}");
    }

    /// <returns>False when somebody has gone on with it in the meantime.</returns>
    private async Task<bool> LoadAsync(long id)
    {
        if (await start.GetAsync(Person, id, Ct) is not { } choice)
        {
            return false;
        }

        Choice = choice;
        return true;
    }
}
