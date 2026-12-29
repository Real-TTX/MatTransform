using MatTransform.Infrastructure.Accounts;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Account;

/// <summary>A new password. Every other device is signed out.</summary>
[SignedIn]
public sealed class PasswordModel(AccountService accounts) : PersonPage
{
    [BindProperty]
    public string? Old { get; set; }

    [BindProperty]
    public string? Password { get; set; }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!await TryAsync(() => accounts.ChangePasswordAsync(Session, Old, Password, Ct)))
        {
            return Page();
        }

        Flash(T("Password.Saved"));
        return Redirect("/account/password");
    }
}
