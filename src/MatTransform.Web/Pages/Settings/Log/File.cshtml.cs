using MatTransform.Core.Log;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Log;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Settings.Log;

/// <summary>The log as a table for a spreadsheet. It goes out while it is read, however long it is.</summary>
[Needs(Right.Manage)]
public sealed class FileModel(LogService log) : PersonPage
{
    public async Task<IActionResult> OnGetAsync(LogFilter show)
    {
        Response.ContentType = "text/csv; charset=utf-8";
        Response.Headers.ContentDisposition = $"attachment; filename=\"{T("LogPage.File")}\"";
        await log.WriteCsvAsync(Person, show, UiDates.Zone, Response.Body, Ct);
        return new EmptyResult();
    }
}
