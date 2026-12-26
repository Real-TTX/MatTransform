using MatTransform.Infrastructure.Accounts;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Account;

/// <summary>The devices the person is signed in with.</summary>
[SignedIn]
public sealed class SessionsModel(SessionService sessions) : PersonPage
{
    public IReadOnlyList<SessionLine> Lines { get; private set; } = [];

    public async Task OnGetAsync() => Lines = await sessions.ListAsync(Session, Ct);

    public async Task<IActionResult> OnPostEndAsync(long id)
    {
        await sessions.EndAsync(Person, id, Ct);
        return Redirect("/account/sessions");
    }

    public async Task<IActionResult> OnPostEndOthersAsync()
    {
        await sessions.EndOthersAsync(Session, Ct);
        return Redirect("/account/sessions");
    }
}
