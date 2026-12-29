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

    /// <summary>Something has just been signed out: the person goes on in the list and not at the top of the page.</summary>
    public bool Changed => TempData.Peek(FlashKey) is not null;

    public async Task<IActionResult> OnPostEndAsync(long id)
    {
        var line = (await sessions.ListAsync(Session, Ct)).FirstOrDefault(line => line.Id == id);
        await sessions.EndAsync(Person, id, Ct);
        if (line is not null)
        {
            Flash(T("Sessions.Ended", Device.Of(line.UserAgent).Name));
        }

        return Redirect("/account/sessions");
    }

    public async Task<IActionResult> OnPostEndOthersAsync()
    {
        await sessions.EndOthersAsync(Session, Ct);
        Flash(T("Sessions.OthersEnded"));
        return Redirect("/account/sessions");
    }
}
