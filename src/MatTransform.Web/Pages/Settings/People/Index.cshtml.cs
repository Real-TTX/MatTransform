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
    /// <summary>Under this name the page for inviting leaves the link when no mail brings it.</summary>
    internal const string LinkKey = "InvitationLink";

    public PageOf<PersonLine> People { get; private set; } = new([], 1, 1, 0);

    public IReadOnlyList<InvitationLine> Invitations { get; private set; } = [];

    public OnceLink? Link { get; private set; }

    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public async Task OnGetAsync()
    {
        var search = ListQuery.Text(Request, "q");
        People = await people.ListAsync(Person, search, ListQuery.Page(Request), Ct);
        Invitations = await invitations.ListAsync(Person, Ct);
        Link = await TakeAsync(LinkKey) is { } url ? new OnceLink(T("People.Link"), url) : null;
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

    public async Task<IActionResult> OnPostWithdrawAsync(long id)
    {
        await invitations.WithdrawAsync(Person, id, Ct);
        Flash(T("People.Withdrawn"));
        return Redirect("/settings/people");
    }
}
