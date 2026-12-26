using MatTransform.Infrastructure.Accounts;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MatTransform.Web.Pages.SignIn;

/// <summary>Where the link from the mail or from an administrator leads: a new password.</summary>
[OpenToAll]
[EnableRateLimiting(RateLimits.SignIn)]
public sealed class ResetModel(ResetService resets, SessionService sessions, SessionCookie cookie) : SignInPage(sessions, cookie)
{
    [BindProperty(SupportsGet = true)]
    public string? Token { get; set; }

    [BindProperty]
    public string? Password { get; set; }

    public bool Works { get; private set; }

    public async Task OnGetAsync() => Works = await resets.WorksAsync(Token, Ct);

    public async Task<IActionResult> OnPostAsync()
    {
        Works = await resets.WorksAsync(Token, Ct);
        var opened = "";
        if (!Works || !await TryAsync(async () => opened = await resets.ResetAsync(Token, Password, Client, Ct)))
        {
            return Page();
        }

        await EnterAsync(opened);
        Flash(T("Reset.Done"));
        return Redirect("/");
    }
}
