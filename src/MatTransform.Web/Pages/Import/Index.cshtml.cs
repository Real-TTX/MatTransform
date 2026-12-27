using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MatTransform.Web.Pages.Import;

/// <summary>Where price lists come in.</summary>
[Needs(Right.Deliver)]
[RoomForUpload]
[RequestSizeLimit(Limits.UploadRequest)]
[RequestFormLimits(MultipartBodyLengthLimit = Limits.UploadRequest)]
[EnableRateLimiting(RateLimits.Upload)]
public sealed class IndexModel(DeliveryService deliveries) : PersonPage
{
    /// <summary>What came in with the last form, when something of it did not.</summary>
    public Arrival? Arrival { get; private set; }

    public void OnGet()
    {
    }

    public async Task<IActionResult> OnPostAsync(List<IFormFile>? files)
    {
        var arrival = new Arrival([], []);
        if (!await TryAsync(async () => arrival = await deliveries.AddAsync(Person, [.. (files ?? []).Select(file => new SentFile(file.FileName, file.Length, file.OpenReadStream))], Ct)))
        {
            return Page();
        }

        if (arrival.Refused.Count > 0)
        {
            Arrival = arrival;
            return Page();
        }

        if (arrival.Added is [var only])
        {
            return Redirect($"/deliveries/{only}?go=1");
        }

        Flash(T("Import.Done", arrival.Added.Count));
        return Redirect("/deliveries");
    }
}
