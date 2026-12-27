using MatTransform.Core.Accounts;
using MatTransform.Core.Common;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Web.Infrastructure;

namespace MatTransform.Web.Pages;

/// <summary>The start page: what waits for somebody, and the place for the next price list.</summary>
[SignedIn]
public sealed class IndexModel(DeliveryService deliveries, TimeProvider clock) : PersonPage
{
    /// <summary>The time where the people are.</summary>
    public DateTime Now { get; } = UiDates.Local(clock.GetUtcNow().UtcDateTime);

    public string Greeting => PersonName.First(Person.Name) is { } name ? $"{T(GreetingAt(Now.Hour))}, {name}" : T(GreetingAt(Now.Hour));

    public bool MayImport => Person.Can(Right.Deliver);

    /// <summary>What waits, the newest first.</summary>
    public PageOf<DeliveryLine> Waiting { get; private set; } = new([], 1, 1, 0);

    /// <summary>Nothing has ever arrived.</summary>
    public bool IsNew { get; private set; }

    public async Task OnGetAsync()
    {
        Waiting = await deliveries.ListAsync(Person, DeliveryFilter.Open, null, 1, Ct);
        IsNew = Waiting.Total == 0 && await deliveries.CountAsync(Person, Ct) == 0;
    }

    internal static string GreetingAt(int hour) => hour switch
    {
        >= 5 and < 11 => "Home.Morning",
        >= 11 and < 18 => "Home.Day",
        _ => "Home.Evening",
    };
}
