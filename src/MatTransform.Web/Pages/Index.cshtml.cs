using MatTransform.Web.Infrastructure;

namespace MatTransform.Web.Pages;

/// <summary>The start page.</summary>
[SignedIn]
public sealed class IndexModel(TimeProvider clock) : PersonPage
{
    /// <summary>The time where the people are.</summary>
    public DateTime Now { get; } = UiDates.Local(clock.GetUtcNow().UtcDateTime);

    public string Greeting => GreetingAt(Now.Hour);

    public string FirstName => Person.Name.Split(' ')[0];

    internal static string GreetingAt(int hour) => hour switch
    {
        >= 5 and < 11 => "Home.Morning",
        >= 11 and < 18 => "Home.Day",
        _ => "Home.Evening",
    };
}
