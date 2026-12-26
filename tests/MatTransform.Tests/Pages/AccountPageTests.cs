using System.Net;
using System.Text.RegularExpressions;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Tests.Pages;

[Collection(DatabaseCollection.Name)]
public sealed partial class AccountPageTests(TestApp app) : IClassFixture<TestApp>
{
    [DbFact]
    public async Task Name_and_language_are_saved_and_the_page_speaks_the_new_language_at_once()
    {
        using var browser = await app.BrowserAsync(await app.AddPersonAsync("Profile"));
        Assert.Equal("/account", (await browser.FillAsync("/account", ("Name", "Berta <b>Beispiel</b>"), ("Language", "en"))).Location);
        var page = await browser.GetAsync("/account");
        Assert.Contains("data-toast=\"Saved.\"", page.Html, StringComparison.Ordinal);
        Assert.Contains("<html lang=\"en\"", page.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("<b>Beispiel", page.Html, StringComparison.Ordinal);

        var refused = await browser.FillAsync("/account", ("Name", " "));
        Assert.Contains("Enter your name.", refused.Text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task The_address_changes_only_with_the_password()
    {
        var person = await app.AddPersonAsync("Address");
        using var browser = await app.BrowserAsync(person);
        Assert.Contains("Das Passwort stimmt nicht.", (await browser.FillAsync("/account/email", ("Email", "new@example.com"), ("Password", "wrong"))).Text, StringComparison.Ordinal);
        Assert.Equal("/account", (await browser.FillAsync("/account/email", ("Email", "new@example.com"), ("Password", TestApp.Password))).Location);
        Assert.Contains("new@example.com", (await browser.GetAsync("/account")).Text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task A_new_password_leaves_only_this_device_signed_in()
    {
        var person = await app.AddPersonAsync("Password");
        using var here = await app.BrowserAsync(person);
        using var there = await app.BrowserAsync(person);
        Assert.Equal("/account/password", (await here.FillAsync("/account/password", ("Old", TestApp.Password), ("Password", "Another-1-Password"))).Location);
        Assert.Contains("Alle anderen Geräte sind abgemeldet.", (await here.GetAsync("/account/password")).Html, StringComparison.Ordinal);
        Assert.Equal("/login", (await there.GetAsync("/")).Location);
    }

    [DbFact]
    public async Task Lost_devices_can_be_signed_out_one_by_one_or_all_at_once()
    {
        var person = await app.AddPersonAsync("Device");
        using var here = await app.BrowserAsync(person);
        using var second = await app.BrowserAsync(person);
        using var third = await app.BrowserAsync(person);
        using var last = await app.BrowserAsync(person, "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) Version/27.0 Safari/605.1.15");
        Assert.Equal("/account/sessions", (await here.PressAsync("/account/sessions", "Abmelden")).Location);
        Assert.Contains("data-toast=\"Safari auf Mac ist abgemeldet.\"", (await here.GetAsync("/account/sessions")).Html, StringComparison.Ordinal);
        Assert.Equal("/login", (await last.GetAsync("/")).Location);
        Assert.Equal(HttpStatusCode.OK, (await second.GetAsync("/")).Status);

        Assert.Equal("/account/sessions", (await here.PressAsync("/account/sessions", "Alle anderen abmelden")).Location);
        Assert.Equal("/login", (await second.GetAsync("/")).Location);
        Assert.Equal("/login", (await third.GetAsync("/")).Location);

        var page = await here.GetAsync("/account/sessions");
        Assert.Contains("data-toast=\"Alle anderen Geräte sind abgemeldet.\"", page.Html, StringComparison.Ordinal);
        Assert.Contains("Dieses Gerät", page.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Alle anderen abmelden", page.Text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task The_cursor_stands_where_something_has_to_be_typed()
    {
        using var browser = await app.BrowserAsync(await app.AddPersonAsync("Cursor"));
        Assert.Equal([], Focused(await browser.GetAsync("/account")));
        Assert.Equal(["Name"], Focused(await browser.FillAsync("/account", ("Name", ""))));
        Assert.Equal(["Email"], Focused(await browser.GetAsync("/account/email")));
        Assert.Equal(["Password"], Focused(await browser.FillAsync("/account/email", ("Password", "wrong"))));
        Assert.Equal(["Old"], Focused(await browser.GetAsync("/account/password")));
        Assert.Equal(["Password"], Focused(await browser.FillAsync("/account/password", ("Old", TestApp.Password), ("Password", TestApp.Password))));
    }

    [DbFact]
    public async Task Nobody_ends_the_session_of_somebody_else()
    {
        var other = await app.AddPersonAsync("Victim");
        using var victim = await app.BrowserAsync(other);
        using var browser = await app.BrowserAsync(await app.AddPersonAsync("Attacker"));
        var id = await app.WithDbAsync(db => db.Sessions.Where(x => x.AccountId == other.Id).Select(x => x.Id).SingleAsync());
        await browser.PostAsync("/account/sessions?handler=End", await browser.TokenAsync("/account"), ("id", id.ToString()));
        Assert.Equal(HttpStatusCode.OK, (await victim.GetAsync("/")).Status);
    }

    [DbFact]
    public async Task The_look_follows_the_account()
    {
        using var browser = await app.BrowserAsync(await app.AddPersonAsync("Look"));
        Assert.Contains("data-theme=\"system\"", (await browser.GetAsync("/")).Html, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/theme", await browser.TokenAsync("/"), ("theme", "dark"))).Status);
        Assert.Contains("data-theme=\"dark\"", (await browser.GetAsync("/")).Html, StringComparison.Ordinal);
    }

    private static IEnumerable<string> Focused(Answer page) => FocusedInput().Matches(page.Html).Select(match => match.Groups[1].Value);

    [GeneratedRegex("<input(?=[^>]*\\sautofocus)[^>]*\\sname=\"([^\"]*)\"")]
    private static partial Regex FocusedInput();
}
