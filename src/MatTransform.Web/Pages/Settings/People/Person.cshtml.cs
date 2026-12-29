using MatTransform.Core.Rights;
using MatTransform.Infrastructure.People;
using MatTransform.Infrastructure.Settings;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Settings.People;

/// <summary>One person: name, address, role, whether they may come in, and help with a lost password or phone. That help keeps what else has been typed.</summary>
[Needs(Right.Manage)]
public sealed class PersonModel(PeopleService people, SettingService settings) : LinkPage(settings)
{
    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Email { get; set; }

    [BindProperty]
    public AppRole? Role { get; set; }

    [BindProperty]
    public bool Disabled { get; set; }

    /// <summary>What the form was filled in with. It changes only together with the fields: otherwise saving once more would take back what somebody else has changed.</summary>
    [BindProperty]
    public uint Version { get; set; }

    public PersonView View { get; private set; } = null!;

    public OnceLink? Link { get; private set; }

    public async Task<IActionResult> OnGetAsync(long id)
    {
        if (id == Person.Id)
        {
            return Redirect("/account"); // nobody changes the own rights
        }

        View = await people.GetAsync(Person, id, Ct);
        Fill();
        return Page();
    }

    public async Task<IActionResult> OnPostSaveAsync(long id)
    {
        if (await TryAsync(() => people.SaveAsync(Person, id, new PersonInput(Name, Email, Role, Disabled, Version), Ct)))
        {
            Flash(T("Page.Saved"));
            return Redirect("/settings/people");
        }

        return await ShowAsync(id);
    }

    public async Task<IActionResult> OnPostDeleteAsync(long id)
    {
        Flash(T("People.Deleted", await people.DeleteAsync(Person, id, Ct)));
        return Redirect("/settings/people");
    }

    public async Task<IActionResult> OnPostNewPasswordAsync(long id)
    {
        var path = await people.NewPasswordAsync(Person, id, Ct);
        var page = await ShowAsync(id);
        Link = await LinkAsync(T("People.PasswordLink", View.Name), path);
        return page;
    }

    public async Task<IActionResult> OnPostTurnOffTwoFactorAsync(long id)
    {
        Version = await people.TurnOffTwoFactorAsync(Person, id, Version, Ct);
        Flash(T("TwoFactor.IsOff"));
        return await ShowAsync(id);
    }

    /// <summary>The page once more, with what was typed.</summary>
    private async Task<IActionResult> ShowAsync(long id)
    {
        View = await people.GetAsync(Person, id, Ct);
        if (Overtaken)
        {
            Fill();
        }

        return Page();
    }

    private void Fill() => (Name, Email, Role, Disabled, Version) = (View.Name, View.Email, View.Role, View.Disabled, View.Version);
}
