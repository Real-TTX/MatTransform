using System.Globalization;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;

namespace MatTransform.Web.Pages;

/// <summary>Everything that went wrong ends here. The page needs no database and shows nothing of the cause, only what to do next.</summary>
[OpenToAll]
[IgnoreAntiforgeryToken]
public sealed class ErrorModel : PortalPage
{
    private static readonly int[] Known = [400, 403, 404, 413, 429];

    public int Code { get; private set; } = 500;

    /// <summary>The page that failed, to open it once more. Loading this one anew would only send the same form again.</summary>
    public string? Again { get; private set; }

    public void OnGet() => Show();

    public void OnPost() => Show();

    private void Show()
    {
        // read by hand: the binding gives up as soon as the form of the request cannot be read
        Code = int.TryParse(Request.Query["code"], NumberStyles.None, CultureInfo.InvariantCulture, out var known) && Known.Contains(known) ? known : 500;
        var refused = HttpContext.Features.Get<IStatusCodeReExecuteFeature>();
        var failed = HttpContext.Features.Get<IExceptionHandlerPathFeature>();
        if (refused is null && failed is null)
        {
            Response.StatusCode = Code = StatusCodes.Status404NotFound; // somebody opened the page by hand
        }

        if (Code is not (StatusCodes.Status403Forbidden or StatusCodes.Status404NotFound))
        {
            var page = refused is null ? failed?.Path + Request.QueryString : refused.OriginalPath + new QueryString(refused.OriginalQueryString);
            Again = Url.IsLocalUrl(page) ? WithoutHandler(page) : null;
        }
    }

    /// <summary>The name of an action is only for sending.</summary>
    private static string WithoutHandler(string address)
    {
        var parts = address.Split('?', 2);
        var kept = QueryHelpers.ParseQuery(parts.ElementAtOrDefault(1)).Where(value => !value.Key.Equals("handler", StringComparison.OrdinalIgnoreCase));
        return parts[0] + new QueryBuilder(kept).ToQueryString();
    }
}
