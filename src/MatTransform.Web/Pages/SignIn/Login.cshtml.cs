using MatTransform.Infrastructure.Accounts;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MatTransform.Web.Pages.SignIn;

/// <summary>Signing in with address and password. While nobody is there yet, it leads to the first registration.</summary>
[OpenToAll]
[EnableRateLimiting(RateLimits.SignIn)]
public sealed class LoginModel(AccountService accounts, SignInService signIn, SessionService sessions, SessionCookie cookie) : SignInPage(sessions, cookie)
{
    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    [BindProperty]
    public string? Email { get; set; }

    [BindProperty]
    public string? Password { get; set; }

    [BindProperty]
    public bool Persistent { get; set; }

    /// <summary>The same sentence whatever was wrong: it must not say whether the address exists or the account waits.</summary>
    public bool Failed { get; private set; }

    public async Task<IActionResult> OnGetAsync() =>
        Visitor.Session is not null ? Back(ReturnUrl, "/") : await accounts.IsFreshAsync(Ct) ? Redirect("/register") : Page();

    public async Task<IActionResult> OnPostAsync()
    {
        var pace = Pace.Start();
        if (await signIn.SignInAsync(Email, Password, Persistent, Client, Ct) is { } token)
        {
            await EnterAsync(token, Persistent);
            return Back(ReturnUrl, "/");
        }

        await pace.EndAsync(Ct);
        Failed = true;
        return Page();
    }
}
