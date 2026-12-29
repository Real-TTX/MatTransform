using MatTransform.Infrastructure.Accounts;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.SignIn;

/// <summary>Ends the session. Only with a form: a link would let any other site sign people out.</summary>
[OpenToAll]
public sealed class LogoutModel(SessionService sessions, SessionCookie cookie) : SignInPage(sessions, cookie)
{
    public IActionResult OnGet() => Redirect("/");

    public async Task<IActionResult> OnPostAsync()
    {
        await LeaveAsync();
        return Redirect("/login");
    }
}
