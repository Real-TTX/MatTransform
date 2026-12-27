using MatTransform.Infrastructure.Deliveries;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Deliveries;

/// <summary>The file as it came. It is only ever saved: a browser would run what a web page brings with it.</summary>
[SignedIn]
public sealed class OriginalModel(DeliveryService deliveries) : PersonPage
{
    public async Task<IActionResult> OnGetAsync(long id)
    {
        var (name, content) = await deliveries.OriginalAsync(Person, id, Ct);
        return File(content, "application/octet-stream", name);
    }
}
