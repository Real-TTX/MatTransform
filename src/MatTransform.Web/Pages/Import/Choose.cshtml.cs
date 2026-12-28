using MatTransform.Core.Common;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Import;

/// <summary>A list is read: is there a profile for it, or who sends it, and where does it go?</summary>
[Needs(Right.Deliver)]
public sealed class ChooseModel(ProfileStart start, DeliveryService deliveries, OrderService orders) : PersonPage
{
    public ProfileChoice Choice { get; private set; } = null!;

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Target { get; set; }

    /// <summary>The profile that somebody has chosen.</summary>
    [BindProperty]
    public long? Profile { get; set; }

    /// <summary>The draft that has the name already.</summary>
    public long? Taken { get; private set; }

    /// <summary>The profile that has the name already.</summary>
    public long? TakenProfile { get; private set; }

    /// <summary>One of the profiles fits, so nobody needs a new one.</summary>
    public bool KnowsIt => Choice.Best is not null;

    /// <summary>Several fit equally well, and only a person can tell.</summary>
    public bool IsTie => Choice.Likely.Count > 1;

    /// <summary>It is one of the profiles that are there.</summary>
    public bool IsKnown => Choice.Likely.Count > 0;

    public string Here => $"/import/{Choice.Id}";

    public bool MayEdit => Person.Can(Right.EditProfiles);

    public async Task<IActionResult> OnGetAsync(long id)
    {
        if (!await LoadAsync(id))
        {
            return Redirect($"/deliveries/{id}");
        }

        (Name, Target) = (Proposed, Choice.Targets.Count > 0 ? Choice.Targets[0].Key : null);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(long id)
    {
        (long Draft, LessonLeft? Left) begun = default;
        if (await TryAsync(async () => begun = await start.BeginAsync(Person, id, Name, Target, Ct), keepTyped: true))
        {
            Tell(begun.Left);
            return Redirect($"/workbench/{begun.Draft}/fields");
        }

        (Taken, TakenProfile) = await start.FindAsync(Person, Name, Ct);
        return await LoadAsync(id) ? Page() : Redirect($"/deliveries/{id}");
    }

    public async Task<IActionResult> OnPostProfileAsync(long id)
    {
        if (await TryAsync(async () => Tell(await orders.ChooseAsync(Person, id, Profile, Ct))))
        {
            return Redirect($"/deliveries/{id}");
        }

        if (!await LoadAsync(id))
        {
            return Redirect($"/deliveries/{id}");
        }

        (Name, Target) = (Name ?? Proposed, Target ?? (Choice.Targets.Count > 0 ? Choice.Targets[0].Key : null));
        return Page();
    }

    public async Task<IActionResult> OnPostDiscardAsync(long id)
    {
        if (await TryAsync(async () => Tell(await deliveries.DeleteAsync(Person, id, Ct))))
        {
            return Redirect("/import");
        }

        return await LoadAsync(id) ? Page() : Redirect($"/deliveries/{id}");
    }

    /// <summary>The name of the supplier as the file has it. Nothing when it has a profile already.</summary>
    private string? Proposed => Choice.Profiles.Any(profile => NameKey.Same(profile.Name, Choice.Supplier ?? "")) ? null : Choice.Supplier;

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
