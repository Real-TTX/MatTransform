using MatTransform.Core.Rights;
using MatTransform.Infrastructure.People;
using MatTransform.Infrastructure.Settings;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Settings.People;

/// <summary>Invites somebody, by mail or with a link to hand over.</summary>
[Needs(Right.Manage)]
public sealed class InviteModel(InvitationService invitations, SettingService settings) : LinkPage(settings)
{
    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Email { get; set; }

    [BindProperty]
    public AppRole? Role { get; set; }

    /// <summary>The person is invited, and no mail brings the link.</summary>
    public OnceLink? Link { get; private set; }

    /// <param name="again">An invitation to send once more: the form is filled in with it.</param>
    public async Task OnGetAsync(long? again)
    {
        var before = again is { } id ? await invitations.GetAsync(Person, id, Ct) : null;
        (Name, Email, Role) = (before?.Name, before?.Email, before?.Role ?? AppRole.Checker);
    }

    public async Task<IActionResult> OnPostAsync()
    {
        InvitationMade? made = null;
        if (!await TryAsync(async () => made = await invitations.InviteAsync(Person, Name, Email, Role, Ct)))
        {
            return Page();
        }

        if (made!.Path is { } path)
        {
            Link = await LinkAsync(T("People.Link", made.Name), path);
            return Page();
        }

        Flash(T("People.Mailed", made.Email));
        return Redirect("/settings/people");
    }
}
