using System.Net;
using MatTransform.Tests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Pages;

/// <summary>An app with a reverse proxy in front, which stands in the settings.</summary>
public sealed class ProxyApp(TestDatabases databases) : TestApp(databases)
{
    protected override void Extend(IWebHostBuilder host) => host.UseSetting("MATTRANSFORM_TRUSTED_PROXIES", "10.1.2.0/24")
        .ConfigureServices(services => services.AddSingleton<IStartupFilter>(new Before(context => context.Connection.RemoteIpAddress = IPAddress.Parse("10.1.2.3"))));
}

/// <summary>An app that is reached directly, and knows no proxy.</summary>
public sealed class DirectApp(TestDatabases databases) : TestApp(databases)
{
    protected override void Extend(IWebHostBuilder host) =>
        host.ConfigureServices(services => services.AddSingleton<IStartupFilter>(new Before(context => context.Connection.RemoteIpAddress = IPAddress.Parse("::ffff:10.1.2.3"))));
}

[Collection(DatabaseCollection.Name)]
public sealed class ProxyTests(ProxyApp app) : IClassFixture<ProxyApp>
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
        Assert.Contains("href=\"/login\"", refused.Html, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/login")).Status);
        Assert.Equal(HttpStatusCode.OK, (await browser.PostFromAsync("203.0.113.8", "/login", token)).Status);
    }
}

[Collection(DatabaseCollection.Name)]
public sealed class DirectTests(DirectApp app) : IClassFixture<DirectApp>
{
    [DbFact]
    public async Task Nobody_gets_more_tries_or_hides_with_an_address_of_the_own_choice()
    {
        var person = await app.AddPersonAsync("Somebody");
        using var browser = app.Browser();
        var token = await browser.TokenAsync("/login");
        Assert.Equal("/", (await browser.PostFromAsync("203.0.113.1", "/login", token, ("Email", person.Email), ("Password", TestApp.Password))).Location);
        var devices = await browser.GetAsync("/account/sessions");
        Assert.Contains(" 10.1.2.3 ", devices.Text, StringComparison.Ordinal); // neither the made-up one nor ::ffff:10.1.2.3

        using var stranger = app.Browser();
        token = await stranger.TokenAsync("/login");
        var answers = await Task.WhenAll(Enumerable.Range(2, Limits.SignInsAMinute).Select(i => stranger.PostFromAsync("203.0.113." + i, "/login", token)));
        Assert.Single(answers, answer => answer.Status == HttpStatusCode.TooManyRequests);
    }
}
