using System.ComponentModel.DataAnnotations;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Profiles;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Profiles;

/// <summary>What a supplier is called.</summary>
[Needs(Right.EditProfiles)]
public sealed class DetailsModel(ProfileService profiles) : PersonPage
{
    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Description { get; set; }

    /// <summary>What the form was filled in with.</summary>
    [BindProperty]
    [DisplayFormat(ConvertEmptyStringToNull = false)]
    public string Seen { get; set; } = "";

    public ProfileView Profile { get; private set; } = null!;

    public string Here => $"/profiles/{Profile.Id}";

    public async Task OnGetAsync(long id)
    {
        Profile = await profiles.GetAsync(Person, id, Ct);
        (Name, Description, Seen) = (Profile.Name, Profile.Description, Profile.Seen);
    }

    public async Task<IActionResult> OnPostAsync(long id)
    {
        if (await TryAsync(() => profiles.SaveDetailsAsync(Person, id, Name, Description, Seen, Ct), keepTyped: true))
        {
            Flash(T("Page.Saved"));
            return Redirect($"/profiles/{id}");
        }

        Profile = await profiles.GetAsync(Person, id, Ct);
        Seen = Newer ? Profile.Seen : Seen;
        return Page();
    }
}
