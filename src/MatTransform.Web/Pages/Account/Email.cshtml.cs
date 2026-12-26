using MatTransform.Infrastructure.Accounts;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Account;

/// <summary>Another address to sign in with. It asks for the password, because whoever has the address has the account.</summary>
[SignedIn]
public sealed class EmailModel(AccountService accounts) : PersonPage
{
    [BindProperty]
    public string? Email { get; set; }

    [BindProperty]
    public string? Password { get; set; }

    public void OnGet() => Email = Person.Email;

    public async Task<IActionResult> OnPostAsync()
    {
        if (!await TryAsync(() => accounts.ChangeEmailAsync(Person, Email, Password, Ct)))
        {
            return Page();
        }

        Flash(T("Page.Saved"));
        return Redirect("/account");
    }
}
