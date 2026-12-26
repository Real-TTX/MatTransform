using System.Globalization;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages;

/// <summary>Everything that went wrong ends here. The page needs no database and shows nothing of the cause, only what to do next.</summary>
[OpenToAll]
[IgnoreAntiforgeryToken]
public sealed class ErrorModel : PortalPage
{
    private static readonly int[] Known = [400, 403, 404, 413, 429];

    public int Code { get; private set; } = 500;

    public void OnGet() => Show();

    public void OnPost() => Show();

    private void Show()
    {
        // read by hand: the binding gives up as soon as the form of the request cannot be read, and that is what one that is too large ends with
        Code = int.TryParse(Request.Query["code"], NumberStyles.None, CultureInfo.InvariantCulture, out var known) && Known.Contains(known) ? known : 500;
        if (Code == 400 && Request.ContentLength > HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>()?.MaxRequestBodySize)
        {
            Response.StatusCode = Code = StatusCodes.Status413PayloadTooLarge;
        }

        if (HttpContext.Features.Get<IStatusCodeReExecuteFeature>() is null && HttpContext.Features.Get<IExceptionHandlerFeature>() is null)
        {
            Response.StatusCode = Code = StatusCodes.Status404NotFound; // somebody opened the page by hand
        }
    }
}
