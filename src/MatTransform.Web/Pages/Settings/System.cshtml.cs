using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Settings;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Settings;

/// <summary>What the app runs on, and the address links in mails begin with.</summary>
[Needs(Right.Manage)]
public sealed class SystemModel(SettingService settings) : PersonPage
{
    [BindProperty]
    public string? Address { get; set; }

    public SystemNumbers Numbers { get; private set; } = new("", 0, 0);

    /// <summary>The installation says which address it is.</summary>
    public bool IsFixed { get; private set; }

    /// <summary>None is saved yet. The field proposes the one under which the administrator works right now.</summary>
    public bool IsProposed { get; private set; }

    public async Task OnGetAsync() => Address = await LoadAsync() ?? Origin;

    public async Task<IActionResult> OnPostAsync()
    {
        if (await TryAsync(() => settings.SaveAddressAsync(Person, Address, Ct)))
        {
            Flash(T("Page.Saved"));
            return Redirect("/settings/system");
        }

        await LoadAsync();
        return Page();
    }

    /// <returns>The address that is saved.</returns>
    private async Task<string?> LoadAsync()
    {
        Numbers = await settings.NumbersAsync(Person, Ct);
        var address = await settings.AddressAsync(Person, Ct);
        (IsFixed, IsProposed) = (address.Fixed, address.Url is null);
        return address.Url;
    }
}
