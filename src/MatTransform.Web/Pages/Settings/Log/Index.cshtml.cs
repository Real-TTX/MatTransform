using System.Globalization;
using MatTransform.Core.Common;
using MatTransform.Core.Log;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Log;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Settings.Log;

/// <summary>What has happened, newest first.</summary>
[Needs(Right.Manage)]
public sealed class IndexModel(LogService log) : PersonPage
{
    [BindProperty(SupportsGet = true)]
    public LogFilter Show { get; set; }

    public PageOf<LogLine> Lines { get; private set; } = new([], 1, 1, 0);

    public PagerModel Pager { get; private set; } = null!;

    public async Task OnGetAsync()
    {
        Lines = await log.ListAsync(Person, Show, ListQuery.Page(Request), Ct);
        Pager = new PagerModel { Page = Lines.Page, PageSize = Lines.Size, Total = Lines.Total, Url = page => Address(Show, page) };
    }

    public static string Address(LogFilter show, int page = 1) => "/settings/log" + QueryString.Create(new[]
    {
        KeyValuePair.Create("show", show == LogFilter.All ? null : show.ToString()),
        KeyValuePair.Create("page", page == 1 ? null : page.ToString(CultureInfo.InvariantCulture)),
    }.Where(pair => pair.Value is not null));

    /// <summary>The tile and the icon of a line.</summary>
    public static (string Tile, string Icon) Look(Severity level) => level switch
    {
        Severity.Error => ("mat-item__tile--error", "x-circle"),
        Severity.Warning => ("mat-item__tile--warn", "alert"),
        _ => ("mat-item__tile--ok", "check"),
    };
}
