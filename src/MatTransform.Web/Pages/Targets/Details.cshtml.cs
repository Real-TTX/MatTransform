using System.ComponentModel.DataAnnotations;
using MatTransform.Core.Rights;
using MatTransform.Core.Targets;
using MatTransform.Infrastructure.Targets;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Targets;

/// <summary>What a target is called.</summary>
[Needs(Right.EditProfiles)]
public sealed class DetailsModel(TargetService targets) : TargetPage(targets)
{
    [BindProperty]
    public TargetInput Input { get; set; } = new(null, null, null);

    /// <summary>What the form was filled in with.</summary>
    [BindProperty]
    [DisplayFormat(ConvertEmptyStringToNull = false)]
    public string Seen { get; set; } = "";

    public async Task OnGetAsync(long id)
    {
        await LoadAsync(id);
        Fill();
    }

    public async Task<IActionResult> OnPostSaveAsync(long id)
    {
        if (await TryAsync(() => Targets.SaveAsync(Person, id, Input, Seen, Ct), keepTyped: true))
        {
            Flash(T("Targets.Saved"));
            return Redirect("/targets");
        }

        await LoadAsync(id);
        if (Newer)
        {
            Seen = Target.Seen;
        }

        return Page();
    }

    public async Task<IActionResult> OnPostDeleteAsync(long id)
    {
        await Targets.DeleteAsync(Person, id, Ct);
        Flash(T("Targets.Deleted"));
        return Redirect("/targets");
    }

    private void Fill() => (Input, Seen) = (new TargetInput(Target.Name, Target.TechnicalName, Target.Description), Target.Seen);
}
