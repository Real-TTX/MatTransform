using MatTransform.Infrastructure.Accounts;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Account;

/// <summary>Takes the choice of the button for light and dark, which the script of the toolkit sends in the background.</summary>
[SignedIn]
public sealed class ThemeModel(AccountService accounts) : PersonPage
{
    public IActionResult OnGet() => Redirect("/account");

    public async Task<IActionResult> OnPostAsync(string? theme)
    {
        await accounts.SaveThemeAsync(Person, theme, Ct);
        return new NoContentResult();
    }
}
