using MatTransform.Core.Rights;
using MatTransform.Core.Targets;
using MatTransform.Infrastructure.Targets;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Targets;

/// <summary>A new target: first its name, then its fields.</summary>
[Needs(Right.EditProfiles)]
public sealed class NewModel(TargetService targets) : PersonPage
{
    [BindProperty]
    public TargetInput Input { get; set; } = new(null, null, null);

    public async Task<IActionResult> OnPostSaveAsync()
    {
        var id = 0L;
        if (!await TryAsync(async () => id = await targets.SaveAsync(Person, null, Input, "", Ct)))
        {
            return Page();
        }

        Flash(T("Targets.Added"));
        return Redirect($"/targets/{id}");
    }
}
