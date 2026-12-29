using MatTransform.Infrastructure.Deliveries;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Deliveries;

/// <summary>A file that MatTransform has written.</summary>
[SignedIn]
public sealed class DownloadModel(ResultService results) : PersonPage
{
    public async Task<IActionResult> OnGetAsync(long id, long file)
    {
        var (name, content) = await results.OpenAsync(Person, id, file, Ct);
        return File(content, "application/octet-stream", name);
    }
}
