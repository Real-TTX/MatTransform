using MatTransform.Web.Infrastructure;

namespace MatTransform.Web.Pages.Account;

/// <summary>
/// "Chrome auf Windows", read from what the browser says about itself. Only good enough to recognise the own devices: a browser can claim anything, and an iPad calls itself
/// a Mac.
/// </summary>
public sealed record Device(string Name, string Icon)
{
    /// <summary>The order counts: nearly every browser also claims to be Chrome or Safari.</summary>
    private static readonly (string Sign, string Name)[] Browsers =
    [
        ("Edg", "Edge"), ("OPR/", "Opera"), ("SamsungBrowser/", "Samsung Internet"), ("Firefox/", "Firefox"), ("FxiOS/", "Firefox"),
        ("Chrome/", "Chrome"), ("CriOS/", "Chrome"), ("Safari/", "Safari"),
    ];

    /// <summary>The order counts here as well: an iPhone mentions the Mac, and Android is a Linux.</summary>
    private static readonly (string Sign, string Name, string Icon)[] Systems =
    [
        ("iPhone", "iPhone", "smartphone"), ("iPad", "iPad", "smartphone"), ("Android", "Android", "smartphone"),
        ("Windows", "Windows", "monitor"), ("Macintosh", "Mac", "monitor"), ("CrOS", "ChromeOS", "monitor"), ("Linux", "Linux", "monitor"),
    ];

    public static Device Of(string? userAgent)
    {
        userAgent ??= "";
        var browser = Browsers.FirstOrDefault(x => userAgent.Contains(x.Sign, StringComparison.Ordinal)).Name;
        var system = Systems.FirstOrDefault(x => userAgent.Contains(x.Sign, StringComparison.Ordinal));
        var name = browser is not null && system.Name is not null ? PageTexts.Get("Sessions.Name", browser, system.Name) : browser ?? system.Name;
        return new Device(name ?? PageTexts.Get("Sessions.Unknown"), system.Icon ?? "help-circle");
    }
}
