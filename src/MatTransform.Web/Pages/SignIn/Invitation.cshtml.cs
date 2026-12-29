using MatTransform.Infrastructure.Accounts;
using MatTransform.Infrastructure.People;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MatTransform.Web.Pages.SignIn;

/// <summary>Where the link of an invitation leads: the person makes the account and is in.</summary>
[OpenToAll]
[EnableRateLimiting(RateLimits.SignIn)]
public sealed class InvitationModel(InvitationService invitations, SessionService sessions, SessionCookie cookie) : SignInPage(sessions, cookie)
{
    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Password { get; set; }

    /// <summary>Nothing when the link no longer works.</summary>
    public InvitationView? Invitation { get; private set; }

    public async Task OnGetAsync(string token)
    {
        Invitation = await invitations.FindAsync(token, Ct);
        Name = Invitation?.Name;
    }

    public async Task<IActionResult> OnPostAsync(string token)
    {
        Invitation = await invitations.FindAsync(token, Ct);
        var opened = "";
        if (Invitation is null || !await TryAsync(async () => opened = await invitations.AcceptAsync(token, Name, Password, PageTexts.Language, Client, Ct)))
        {
            return Page();
        }

        await EnterAsync(opened);
        return Redirect("/");
    }
}
