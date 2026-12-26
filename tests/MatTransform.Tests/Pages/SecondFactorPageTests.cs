using System.Net;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Tests.Support;
using MatTransform.Web.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Pages;

[Collection(DatabaseCollection.Name)]
public sealed class SecondFactorPageTests(TestApp app) : IClassFixture<TestApp>
{
    private const string Page = SecondFactor.Page;

    [DbFact]
    public async Task It_is_set_up_with_the_app_and_the_recovery_codes_are_shown_once()
    {
        using var browser = await app.BrowserAsync(await app.AddPersonAsync("Setup"));
        var (key, codes) = await SecondFactor.TurnOnAsync(app, browser);
        Assert.Equal(10, codes.Count);
        Assert.Matches("^[A-Z2-7]{32}$", key);
        var page = await browser.GetAsync(Page);
        Assert.DoesNotContain(codes[0], page.Html, StringComparison.Ordinal);
        Assert.Contains("Noch 10 Wiederherstellungscodes", page.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("data:image", (await browser.GetAsync(Page + "?setup=true")).Html, StringComparison.Ordinal); // the key is never shown again

        page = await browser.PressAsync(Page, "Neue Codes erstellen");
        var renewed = SecondFactor.CodesOn(page);
        Assert.Equal(10, renewed.Except(codes).Count());
        Assert.Contains(string.Join("%0D%0A", renewed), page.Html, StringComparison.Ordinal); // the file has the same
        Assert.DoesNotContain(renewed[0], (await browser.GetAsync(Page)).Html, StringComparison.Ordinal);

        Assert.Equal(Page, (await browser.PostAsync(Page + "?handler=TurnOff", await browser.TokenAsync(Page))).Location);
        page = await browser.GetAsync(Page);
        Assert.Contains("data-toast=\"Der zweite Faktor ist aus.\"", page.Html, StringComparison.Ordinal);
        Assert.Contains("Einrichten", page.Text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task After_fifteen_minutes_the_password_is_asked_for_first()
    {
        using var browser = await app.BrowserAsync(await app.AddPersonAsync("Later"));
        Assert.DoesNotContain("name=\"Password\"", (await browser.GetAsync(Page)).Html, StringComparison.Ordinal);
        app.Clock.Move(TimeSpan.FromMinutes(16));
        Assert.Contains("Das Passwort stimmt nicht.", (await browser.FillAsync(Page, ("Password", "wrong"))).Text, StringComparison.Ordinal);
        Assert.Equal(Page + "?setup=true", (await browser.FillAsync(Page, ("Password", TestApp.Password))).Location);
    }

    [DbFact]
    public async Task Whoever_takes_too_long_or_begins_on_another_device_is_told_to_begin_again()
    {
        const string setup = Page + "?setup=true";
        const string told = "Der Schlüssel gilt nicht mehr. Richte es noch einmal ein.";
        var person = await app.AddPersonAsync("Slow");
        using var here = await app.BrowserAsync(person);
        using var there = await app.BrowserAsync(person);
        await here.PressAsync(Page, "Einrichten");
        var open = await here.GetAsync(setup);
        app.Clock.Move(TimeSpan.FromMinutes(16));
        var late = await here.SendAsync(open, ("Code", "123456"));
        Assert.Equal(HttpStatusCode.OK, late.Status);
        Assert.Contains(told, late.Text, StringComparison.Ordinal);
        Assert.Contains("Einrichten", late.Text, StringComparison.Ordinal);

        await here.FillAsync(Page, ("Password", TestApp.Password));
        open = await here.GetAsync(setup);
        await there.FillAsync(Page, ("Password", TestApp.Password));
        Assert.Contains(told, (await here.SendAsync(open, ("Code", "123456"))).Text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task Between_the_password_and_the_code_nothing_opens_but_the_page_for_the_code()
    {
        var person = await app.AddPersonAsync("Between", AppRole.Administrator);
        using var first = await app.BrowserAsync(person);
        var (key, codes) = await SecondFactor.TurnOnAsync(app, first);

        using var browser = app.Browser();
        Assert.Equal("/about", (await browser.FillAsync("/login?returnUrl=%2Fabout", ("Email", person.Email), ("Password", TestApp.Password), ("Persistent", "true"))).Location);
        Assert.Equal("/login/code?returnUrl=%2Fabout", (await browser.GetAsync("/about")).Location);
        Assert.Equal("/login/code", (await browser.GetAsync("/")).Location);
        Assert.Equal("/login/code?returnUrl=%2Fsettings%2Fpeople", (await browser.GetAsync("/settings/people")).Location);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/login")).Status); // somebody else may want to sign in here

        const string page = "/login/code?returnUrl=%2Fabout";
        var half = browser.Cookie(SessionCookie.Name)!;
        Assert.Contains("Der Code stimmt nicht.", (await browser.FillAsync(page, ("Code", "000000"))).Text, StringComparison.Ordinal);
        app.Clock.Move(TimeSpan.FromSeconds(30));
        var answer = await browser.FillAsync(page, ("Code", SecondFactor.CodeOf(app, key)));
        Assert.Equal("/about", answer.Location);
        Assert.Contains("max-age", answer.Headers.GetValues("Set-Cookie").Single(x => x.StartsWith(SessionCookie.Name + "=", StringComparison.Ordinal)), StringComparison.OrdinalIgnoreCase); // still what was ticked before
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/about")).Status);
        Assert.NotEqual(half, browser.Cookie(SessionCookie.Name));
        using var copy = app.Browser();
        copy.SetCookie(SessionCookie.Name, half);
        Assert.Equal("/login", (await copy.GetAsync("/")).Location); // the token from before the code is worth nothing

        // without the phone, and never to another site
        using var other = app.Browser();
        await other.FillAsync("/login", ("Email", person.Email), ("Password", TestApp.Password));
        Assert.Contains("Gib den Code ein.", (await other.GetAsync("/login/code?recovery=true")).Html, StringComparison.Ordinal);
        Assert.Equal("/", (await other.FillAsync("/login/code?recovery=true&returnUrl=%2F%2Fexample.com", ("Code", codes[3].ToLowerInvariant()))).Location);
        Assert.Contains("Noch 9 Wiederherstellungscodes", (await other.GetAsync(Page)).Text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task Whoever_goes_back_to_the_sign_in_leaves_no_half_session_behind()
    {
        var person = await app.AddPersonAsync("Back");
        using var first = await app.BrowserAsync(person);
        await SecondFactor.TurnOnAsync(app, first);
        using var browser = app.Browser();
        await browser.FillAsync("/login", ("Email", person.Email), ("Password", TestApp.Password));
        var half = browser.Cookie(SessionCookie.Name)!;
        await browser.FillAsync("/login", ("Email", (await app.AddPersonAsync("Instead")).Email), ("Password", TestApp.Password));
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/")).Status);
        Assert.Null(await app.WithAsync(sp => sp.GetRequiredService<SessionService>().FindHalfAsync(half)));
    }
}
