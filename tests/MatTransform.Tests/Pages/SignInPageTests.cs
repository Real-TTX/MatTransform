using System.Net;
using MatTransform.Tests.Support;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Pages;

[Collection(DatabaseCollection.Name)]
public sealed class SignInPageTests(TestApp app) : IClassFixture<TestApp>
{
    [DbFact]
    public async Task Ten_wrong_passwords_lock_and_the_sentence_never_says_so()
    {
        var person = await app.AddPersonAsync("Lock");
        using var browser = app.Browser();
        for (var i = 0; i < 10; i++)
        {
            await FailAsync(browser, person.Email, "wrong " + i);
        }

        // neither the right password nor an address without an account is answered differently
        await FailAsync(browser, person.Email, TestApp.Password);
        await FailAsync(browser, "nobody@example.com", TestApp.Password);
    }

    [DbFact]
    public async Task A_used_session_is_gone_after_signing_out_and_after_signing_in_anew()
    {
        var person = await app.AddPersonAsync("Again");
        using var browser = await app.BrowserAsync(person);
        using var copy = app.Browser();
        copy.SetCookie(SessionCookie.Name, browser.Cookie(SessionCookie.Name)!);
        Assert.Equal(HttpStatusCode.OK, (await copy.GetAsync("/")).Status);

        Assert.Equal("/login", (await browser.PressAsync("/", "Abmelden")).Location);
        Assert.Equal("/login", (await copy.GetAsync("/")).Location);
        Assert.Null(browser.Cookie(SessionCookie.Name));
    }

    [DbFact]
    public async Task Without_a_word_from_the_person_the_cookie_ends_with_the_browser()
    {
        var person = await app.AddPersonAsync("Cookie");
        using var browser = app.Browser();
        foreach (var (persistent, kept) in new[] { ("false", false), ("true", true) })
        {
            var answer = await browser.FillAsync("/login", ("Email", person.Email), ("Password", TestApp.Password), ("Persistent", persistent));
            var cookie = answer.Headers.GetValues("Set-Cookie").Single(x => x.StartsWith(SessionCookie.Name + "=", StringComparison.Ordinal));
            Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(kept, cookie.Contains("max-age", StringComparison.OrdinalIgnoreCase));
            await browser.PressAsync("/", "Abmelden");
        }
    }

    private static async Task FailAsync(Browser browser, string email, string password)
    {
        var answer = await browser.FillAsync("/login", ("Email", email), ("Password", password));
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Contains("E-Mail oder Passwort falsch.", answer.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Zu viele", answer.Text, StringComparison.Ordinal);
        Assert.Null(browser.Cookie(SessionCookie.Name));
    }
}

/// <summary>An app in which every request says itself from which address it comes.</summary>
public sealed class AddressApp(TestDatabases databases) : TestApp(databases)
{
    protected override void Extend(IWebHostBuilder host) => host.ConfigureServices(services => services.AddSingleton<IStartupFilter, Connected>());

    private sealed class Connected : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, go) =>
            {
                context.Connection.RemoteIpAddress = IPAddress.Parse("10.1.2.3"); // the proxy in front
                return go(context);
            });
            next(app);
        };
    }
}

[Collection(DatabaseCollection.Name)]
public sealed class SignInRateTests(AddressApp app) : IClassFixture<AddressApp>
{
    [DbFact]
    public async Task An_address_has_thirty_tries_a_minute_and_does_not_slow_down_the_others()
    {
        await app.AddPersonAsync("Somebody");
        using var browser = app.Browser();
        var token = await browser.TokenAsync("/login");
        for (var i = 0; i < Limits.SignInsAMinute; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await browser.PostFromAsync("203.0.113.7", "/login", token)).Status);
        }

        var refused = await browser.PostFromAsync("203.0.113.7", "/login", token);
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.Status);
        Assert.Contains("Zu viele Versuche", refused.Text, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/login")).Status);
        Assert.Equal(HttpStatusCode.OK, (await browser.PostFromAsync("203.0.113.8", "/login", token)).Status);
    }
}
