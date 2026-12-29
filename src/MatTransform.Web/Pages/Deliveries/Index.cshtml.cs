using System.Globalization;
using MatTransform.Core.Common;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Web.Infrastructure;

namespace MatTransform.Web.Pages.Deliveries;

/// <summary>Every file that has arrived.</summary>
[SignedIn]
public sealed class IndexModel(DeliveryService deliveries) : PersonPage
{
    private const string Address = "/deliveries";

    public DeliveryFilter Show { get; private set; }

    public PageOf<DeliveryLine> Lines { get; private set; } = new([], 1, 1, 0);

    public int Total { get; private set; }

    /// <summary>How many wait for somebody.</summary>
    public int Open { get; private set; }

    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public bool MayImport => Person.Can(Right.Deliver);

    /// <summary>As long as something is going on this page looks how it goes on.</summary>
    public string? Again { get; private set; }

    /// <summary>What became of the files that somebody has just imported.</summary>
    public ArrivedFiles? Arrived { get; private set; }

    /// <param name="new">The numbers of these files.</param>
    public async Task OnGetAsync(List<long>? @new)
    {
        Arrived = @new is { Count: > 0 and <= Limits.Uploads } ? await deliveries.ArrivedAsync(Person, @new, Ct) : null;
        Show = Enum.TryParse<DeliveryFilter>(Request.Query["show"], ignoreCase: true, out var show) && Enum.IsDefined(show) ? show : DeliveryFilter.All;
        var search = ListQuery.Text(Request, "q");
        Lines = await deliveries.ListAsync(Person, Show, search, ListQuery.Page(Request), Ct);
        (Total, Open) = (await deliveries.CountAsync(Person, Ct), await deliveries.CountOpenAsync(Person, Ct));
        Again = Lines.Rows.Any(line => DeliveryStates.Busy.Contains(line.State)) ? string.Join('-', Lines.Rows.Select(line => (int)line.State)) : null;
        Toolbar = new ToolbarModel
        {
            Id = "deliveries",
            Action = Address,
            Label = T("Nav.Deliveries"),
            Search = search,
            SearchPlaceholder = T("Deliveries.Search"),
            Total = Lines.Total,
            Matching = Lines.Total,
            Noun = T("Deliveries.Noun"),
            NounOne = T("Deliveries.Noun.One"),
            Keep = new Dictionary<string, string?> { ["show"] = Show == DeliveryFilter.All ? null : Show.ToString() },
        };
        Pager = new PagerModel { Page = Lines.Page, PageSize = Lines.Size, Total = Lines.Total, Url = Toolbar.UrlWithPage };
    }

    /// <summary>The same search in another tab.</summary>
    public string AddressOf(DeliveryFilter show) => Address + QueryString.Create(new Dictionary<string, string?> { ["show"] = show == DeliveryFilter.All ? null : show.ToString(), ["q"] = Toolbar.Search }.Where(part => !string.IsNullOrEmpty(part.Value)));
}
