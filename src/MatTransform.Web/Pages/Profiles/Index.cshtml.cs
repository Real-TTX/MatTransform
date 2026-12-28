using MatTransform.Core.Common;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Profiles;
using MatTransform.Web.Infrastructure;

namespace MatTransform.Web.Pages.Profiles;

/// <summary>All suppliers that MatTransform knows.</summary>
[SignedIn]
public sealed class IndexModel(ProfileService profiles) : PersonPage
{
    public PageOf<ProfileLine> Lines { get; private set; } = new([], 1, 1, 0);

    public int Total { get; private set; }

    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    /// <summary>A profile comes from a price list, and not everybody may make one.</summary>
    public bool MayBegin => Person.Can(Right.EditProfiles) && Person.Can(Right.Deliver);

    /// <summary>A profile from a file may bring targets and rules along.</summary>
    public bool MayTake => Person.Can(Right.Manage);

    public async Task OnGetAsync()
    {
        var search = ListQuery.Text(Request, "q");
        Lines = await profiles.ListAsync(Person, search, ListQuery.Page(Request), Ct);
        Total = await profiles.CountAsync(Person, Ct);
        Toolbar = new ToolbarModel
        {
            Id = "profiles",
            Action = "/profiles",
            Label = T("Nav.Profiles"),
            Search = search,
            SearchPlaceholder = T("Profiles.Search"),
            Total = Lines.Total,
            Matching = Lines.Total,
            Noun = T("Nav.Profiles"),
            NounOne = T("Choose.Profile"),
        };
        Pager = new PagerModel { Page = Lines.Page, PageSize = Lines.Size, Total = Lines.Total, Url = Toolbar.UrlWithPage };
    }
}
