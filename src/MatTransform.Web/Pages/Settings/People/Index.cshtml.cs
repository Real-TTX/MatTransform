using System.Globalization;
using MatTransform.Core.Common;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.People;
using MatTransform.Infrastructure.Settings;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Settings.People;

/// <summary>Who may come in, and who is invited.</summary>
[Needs(Right.Manage)]
public sealed class IndexModel(PeopleService people, InvitationService invitations, SettingService settings) : LinkPage(settings)
{
    public PageOf<PersonLine> People { get; private set; } = new([], 1, 1, 0);

    public IReadOnlyList<InvitationLine> Invitations { get; private set; } = [];

    /// <summary>To hand over in place of a mail that does not get out.</summary>
    public OnceLink? Link { get; private set; }

    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public async Task OnGetAsync()
    {
        var search = ListQuery.Text(Request, "q");
        People = await people.ListAsync(Person, search, ListQuery.Page(Request), Ct);
        Invitations = await invitations.ListAsync(Person, search, Ct);
        Toolbar = new ToolbarModel
        {
            Id = "people",
            Action = "/settings/people",
            Label = T("People.Title"),
            Search = search,
            SearchPlaceholder = T("People.Search"),
            Total = await people.CountAsync(Person, Ct),
            Matching = People.Total,
            Noun = T("People.Noun"),
            NounOne = T("People.Noun.One"),
        };
        Pager = new PagerModel
        {
            Page = People.Page,
            PageSize = People.Size,
            Total = People.Total,
            Url = page => "/settings/people" + QueryString.Create([KeyValuePair.Create("q", search), KeyValuePair.Create("page", (string?)page.ToString(CultureInfo.InvariantCulture))]),
        };
    }

    /// <summary>What stands in place of the day until which an invitation holds, when there is something to do.</summary>
    public static (string Pill, string? Text) Look(InvitationLine line) => line switch
    {
        { Expired: true } => ("mat-pill--warn", T("People.Expired")),
        { Mail: InvitationMail.Failed } => ("mat-pill--error", T("People.MailFailed")),
        { Mail: InvitationMail.Waiting } => ("mat-pill--warn", T("People.MailWaits")),
        _ => ("", null),
    };

    public async Task<IActionResult> OnPostLinkAsync(long id)
    {
        var made = await invitations.MakeLinkAsync(Person, id, Ct);
        Link = await LinkAsync(T("People.Link", made.Name), made.Path!);
        await OnGetAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostWithdrawAsync(long id)
    {
        await invitations.WithdrawAsync(Person, id, Ct);
        Flash(T("People.Withdrawn"));
        return Redirect("/settings/people");
    }
}
