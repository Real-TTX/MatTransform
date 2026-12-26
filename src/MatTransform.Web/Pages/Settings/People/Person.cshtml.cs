using MatTransform.Core.Rights;
using MatTransform.Infrastructure.People;
using MatTransform.Infrastructure.Settings;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Settings.People;

/// <summary>One person: name, address, role, whether they may come in, and help with a lost password or phone.</summary>
[Needs(Right.Manage)]
public sealed class PersonModel(PeopleService people, SettingService settings) : LinkPage(settings)
{
    private const string LinkKey = "PasswordLink";

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Email { get; set; }

    [BindProperty]
    public AppRole? Role { get; set; }

    [BindProperty]
    public bool Disabled { get; set; }

    [BindProperty]
    public uint Version { get; set; }

    public PersonView View { get; private set; } = null!;

    public OnceLink? Link { get; private set; }

    public async Task OnGetAsync(long id)
    {
        View = await people.GetAsync(Person, id, Ct);
        (Name, Email, Role, Disabled) = (View.Name, View.Email, View.Role, View.Disabled);
        Link = await TakeAsync(LinkKey + id) is { } url ? new OnceLink(T("People.PasswordLink", View.Name), url) : null;
    }

    public async Task<IActionResult> OnPostSaveAsync(long id)
    {
        if (await TryAsync(() => people.SaveAsync(Person, id, new PersonInput(Name, Email, Role, Disabled, Version), Ct)))
        {
            Flash(T("Page.Saved"));
            return Redirect("/settings/people");
        }

        View = await people.GetAsync(Person, id, Ct);
        return Page();
    }

    public async Task<IActionResult> OnPostDeleteAsync(long id)
    {
        var name = "";
        if (await TryAsync(async () => name = await people.DeleteAsync(Person, id, Ct)))
        {
            Flash(T("People.Deleted", name));
            return Redirect("/settings/people");
        }

        View = await people.GetAsync(Person, id, Ct);
        return Page();
    }

    public async Task<IActionResult> OnPostNewPasswordAsync(long id)
    {
        Hand(LinkKey + id, await people.NewPasswordAsync(Person, id, Ct));
        return Redirect("/settings/people/" + id);
    }

    public async Task<IActionResult> OnPostRemoveTwoFactorAsync(long id)
    {
        await people.RemoveTwoFactorAsync(Person, id, Ct);
        Flash(T("People.TwoFactorRemoved"));
        return Redirect("/settings/people/" + id);
    }
}
