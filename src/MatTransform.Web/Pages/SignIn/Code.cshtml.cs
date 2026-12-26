using MatTransform.Infrastructure.Accounts;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MatTransform.Web.Pages.SignIn;

/// <summary>The second step of the sign-in: the code from the app, or one from the list when the phone is gone.</summary>
[HalfSignedIn]
[EnableRateLimiting(RateLimits.SignIn)]
public sealed class CodeModel(TwoFactorService twoFactor, SessionService sessions, SessionCookie cookie) : SignInPage(sessions, cookie)
{
    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    [BindProperty(SupportsGet = true)]
    public bool Recovery { get; set; }

    [BindProperty]
    public string? Code { get; set; }

    public string Here(bool recovery) => "/login/code" + QueryString.Create(
        new Dictionary<string, string?> { ["recovery"] = recovery ? "true" : null, ["returnUrl"] = ReturnUrl }.Where(pair => pair.Value is not null));

    public async Task<IActionResult> OnPostAsync()
    {
        var half = Visitor.Half!;
        string? token = null;
        if (!await TryAsync(async () => token = await twoFactor.SignInAsync(half, Code, Ct)))
        {
            return Page();
        }

        if (token is null)
        {
            return Redirect("/login"); // somebody has signed it out in the meantime
        }

        await EnterAsync(token, half.Persistent);
        return Back(ReturnUrl, "/");
    }
}
