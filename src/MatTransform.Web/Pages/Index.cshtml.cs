using MatTransform.Core.Accounts;
using MatTransform.Core.Common;
using MatTransform.Core.Deliveries;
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

    /// <summary>What is open waits for this person: not everybody may make a profile for a new supplier.</summary>
    public bool IsAsked => MayImport && (Person.Can(Right.EditProfiles) || Waiting.Rows.All(line => line.State != DeliveryState.Choosing));

    /// <summary>What a delivery asks for, and where to do that. Without a question the page says how large the list is.</summary>
    public (string? Text, string Url) Ask(DeliveryLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var mayEdit = Person.Can(Right.EditProfiles);
        return line switch
        {
            { State: DeliveryState.Check } => (line.IsBlocked ? T("Home.Blocked", line.FileName) : MayImport ? T("Home.Check", line.FileName) : line.FileName, $"/deliveries/{line.Id}"),
            { State: DeliveryState.Failed } => (T(line.Rows is null ? "Deliveries.Failed" : "Deliveries.NotCalculated"), $"/deliveries/{line.Id}"),
            { State: DeliveryState.Choosing } when mayEdit => (T("Home.Choose"), $"/import/{line.Id}"),
            { Draft: { } draft } => (draft.Wrong is > 0 and var wrong ? T("Delivery.Begun.Wrong", draft.Filled, draft.Fields, wrong) : T("Delivery.Begun", draft.Filled, draft.Fields), mayEdit ? $"/workbench/{draft.Id}" : $"/deliveries/{line.Id}"),
            _ => (null, $"/deliveries/{line.Id}"),
        };
    }

    /// <summary>What waits, the newest first.</summary>
    public PageOf<DeliveryLine> Waiting { get; private set; } = new([], 1, 1, 0);

    /// <summary>Nothing has ever arrived.</summary>
    public bool IsNew { get; private set; }

    public async Task OnGetAsync()
    {
        Waiting = await deliveries.WaitingAsync(Person, Ct);
        IsNew = Waiting.Total == 0 && await deliveries.CountAsync(Person, Ct) == 0;
    }

    internal static string GreetingAt(int hour) => hour switch
    {
        >= 5 and < 11 => "Home.Morning",
        >= 11 and < 18 => "Home.Day",
        _ => "Home.Evening",
    };
}
