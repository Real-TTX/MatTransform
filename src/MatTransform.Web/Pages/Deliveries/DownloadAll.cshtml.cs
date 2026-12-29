using MatTransform.Infrastructure.Deliveries;
using MatTransform.Infrastructure.Files;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace MatTransform.Web.Pages.Deliveries;

/// <summary>All files that MatTransform has written for a delivery, as one ZIP.</summary>
[SignedIn]
public sealed class DownloadAllModel(ResultService results) : PersonPage
{
    public async Task<IActionResult> OnGetAsync(long id)
    {
        var (list, files) = await results.OpenAllAsync(Person, id, Ct);
        Response.ContentType = "application/zip";
        var name = new ContentDispositionHeaderValue("attachment");
        name.SetHttpFileName(Path.GetFileNameWithoutExtension(list) + ".zip");
        Response.Headers.ContentDisposition = name.ToString();
        await FilePack.WriteAsync(Response.BodyWriter.AsStream(), files, UiDates.Local, Ct);
        return new EmptyResult();
    }
}
