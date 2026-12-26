using MatTransform.Infrastructure.Accounts;
using MatTransform.Web.Infrastructure;

namespace MatTransform.Web.Pages.SignIn;

/// <summary>A page for somebody who is not signed in yet.</summary>
public abstract class OpenPage : PortalPage
{
    /// <summary>The field in which the cursor starts: the one with the mistake, else <paramref name="first"/>.</summary>
    public string FocusOn(string first) => ModelState.FirstOrDefault(field => field.Key.Length > 0 && field.Value?.Errors.Count > 0).Key ?? first;

    /// <summary>Somebody is in. Whoever was signed in here before is signed out, so that no session stays behind that nobody can end.</summary>
    protected async Task EnterAsync(string token, bool persistent = false)
    {
        var services = HttpContext.RequestServices;
        if (Visitor.Session is { } before)
        {
            await services.GetRequiredService<SessionService>().EndAsync(before.Person, before.Id, Ct);
        }

        services.GetRequiredService<SessionCookie>().Write(Response, token, persistent);
    }
}
