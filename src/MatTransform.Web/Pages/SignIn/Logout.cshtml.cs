using MatTransform.Infrastructure.Accounts;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.SignIn;

/// <summary>Ends the session. Only with a form: a link would let any other site sign people out.</summary>
[OpenToAll]
public sealed class LogoutModel(SessionService sessions, SessionCookie cookie) : PortalPage
{
    public IActionResult OnGet() => Redirect("/");

    public async Task<IActionResult> OnPostAsync()
    {
        if (Visitor.Session is { } session)
        {
            await sessions.EndAsync(session.Person, session.Id, Ct);
        }

        cookie.Delete(Response);
        return Redirect("/login");
    }
}
