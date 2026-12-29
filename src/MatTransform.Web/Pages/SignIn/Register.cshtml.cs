using MatTransform.Infrastructure.Accounts;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MatTransform.Web.Pages.SignIn;

/// <summary>The first account. It becomes the administrator, afterwards the page is closed.</summary>
[OpenToAll]
[EnableRateLimiting(RateLimits.SignIn)]
public sealed class RegisterModel(AccountService accounts, SessionService sessions, SessionCookie cookie) : SignInPage(sessions, cookie)
{
    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Email { get; set; }

    [BindProperty]
    public string? Password { get; set; }

    public async Task<IActionResult> OnGetAsync() => await accounts.IsFreshAsync(Ct) ? Page() : Redirect("/login");

    public async Task<IActionResult> OnPostAsync()
    {
        if (!await accounts.IsFreshAsync(Ct))
        {
            return Redirect("/login");
        }

        var token = "";
        if (!await TryAsync(async () => token = await accounts.RegisterFirstAsync(Name, Email, Password, PageTexts.Language, Client, Ct)))
        {
            return Page();
        }

        await EnterAsync(token);
        return Redirect("/");
    }
}
