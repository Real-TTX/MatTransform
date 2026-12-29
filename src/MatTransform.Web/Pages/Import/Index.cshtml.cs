using System.Globalization;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Infrastructure.Profiles;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MatTransform.Web.Pages.Import;

/// <summary>Where price lists come in.</summary>
[Needs(Right.Deliver)]
[RoomForUpload("/import")]
[RequestSizeLimit(Limits.UploadRequest)]
[RequestFormLimits(MultipartBodyLengthLimit = Limits.UploadRequest)]
[EnableRateLimiting(RateLimits.Upload)]
public sealed class IndexModel(DeliveryService deliveries, ProfileService profiles) : PersonPage
{
    /// <summary>What came in with the last form, when something of it did not.</summary>
    public Arrival? Arrival { get; private set; }

    /// <summary>The supplier the files come from, when somebody brings them to its page.</summary>
    [BindProperty(SupportsGet = true)]
    public long? Profile { get; set; }

    /// <summary>What that one is called.</summary>
    public string? Supplier { get; private set; }

    public Task OnGetAsync() => NameAsync();

    public async Task<IActionResult> OnPostAsync(List<IFormFile>? files)
    {
        var arrival = new Arrival([], []);
        if (!await TryAsync(async () => arrival = await deliveries.AddAsync(Person, [.. (files ?? []).Select(file => new SentFile(file.FileName, file.Length, file.OpenReadStream))], Ct, Profile)))
        {
            await NameAsync();
            return Page();
        }

        if (arrival.Refused.Count > 0)
        {
            await NameAsync();
            Arrival = arrival;
            return Page();
        }

        if (arrival.Added is [var only])
        {
            return Redirect($"/deliveries/{only}?go=1");
        }

        return Redirect("/deliveries" + QueryString.Create(arrival.Added.Select(id => KeyValuePair.Create<string, string?>("new", id.ToString(CultureInfo.InvariantCulture)))));
    }

    /// <summary>Somebody may have deleted the profile; then the files are like all others.</summary>
    private async Task NameAsync()
    {
        Supplier = Profile is { } id ? await profiles.NameAsync(Person, id, Ct) : null;
        Profile = Supplier is null ? null : Profile;
    }
}
