using MatTransform.Core.Common;
using MatTransform.Infrastructure.Profiles;
using MatTransform.Web.Infrastructure;

namespace MatTransform.Web.Pages.Profiles;

/// <summary>All versions of a profile.</summary>
[SignedIn]
public sealed class VersionsModel(VersionService versions) : PersonPage
{
    public long Id { get; private set; }

    public string Name { get; private set; } = "";

    public PageOf<VersionLine> Lines { get; private set; } = new([], 1, 1, 0);

    public PagerModel Pager => new() { Page = Lines.Page, PageSize = Lines.Size, Total = Lines.Total, Url = page => $"{Here}/versions?page={page}" };

    public string Here => $"/profiles/{Id}";

    public async Task OnGetAsync(long id)
    {
        Id = id;
        (Name, Lines) = await versions.ListAsync(Person, id, ListQuery.Page(Request), Ct);
    }
}
