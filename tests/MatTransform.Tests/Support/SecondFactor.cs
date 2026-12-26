using System.Text.RegularExpressions;
using MatTransform.Infrastructure.Accounts;

namespace MatTransform.Tests.Support;

/// <summary>Uses the pages of the second factor the way a person with an authenticator app does.</summary>
internal static partial class SecondFactor
{
    public const string Page = "/account/two-factor";

    /// <summary>Sets it up with the key that stands on the page.</summary>
    public static async Task<(string Key, IReadOnlyList<string> Codes)> TurnOnAsync(TestApp app, Browser browser)
    {
        Assert.Equal(Page + "?setup=true", (await browser.PressAsync(Page, "Einrichten")).Location);
        var setup = await browser.GetAsync(Page + "?setup=true");
        Assert.Contains("src=\"data:image/png;base64,", setup.Html, StringComparison.Ordinal);
        var key = Key().Match(setup.Html).Groups[1].Value;
        Assert.Contains("Der Code stimmt nicht.", (await browser.FillAsync(Page + "?setup=true", ("Code", "000000"))).Text, StringComparison.Ordinal);
        Assert.Equal(Page, (await browser.FillAsync(Page + "?setup=true", ("Code", CodeOf(app, key)))).Location);
        return (key, CodesOn(await browser.GetAsync(Page)));
    }

    /// <summary>What the app on the phone shows now.</summary>
    public static string CodeOf(TestApp app, string key) => Totp.CodeAt(key, Totp.StepOf(app.Clock.GetUtcNow().UtcDateTime));

    /// <summary>The recovery codes, on the one page that shows them.</summary>
    public static IReadOnlyList<string> CodesOn(Answer page) => [.. Code().Matches(page.Html).Select(match => match.Groups[1].Value)];

    [GeneratedRegex("data-copy=\"([A-Z2-7]{32})\"")]
    private static partial Regex Key();

    [GeneratedRegex("<li><code>([^<]+)</code></li>")]
    private static partial Regex Code();
}
