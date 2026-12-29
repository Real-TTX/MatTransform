using System.Net;
using MatTransform.Tests.Support;
using MatTransform.Web.Infrastructure;
using MatTransform.Web.Pages;

namespace MatTransform.Tests.Pages;

/// <summary>What every page has around it.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class FrameTests(TestApp app) : IClassFixture<TestApp>
{
    [DbFact]
    public async Task Every_answer_forbids_foreign_scripts_and_frames()
    {
        await app.AddPersonAsync("Headers");
        using var browser = app.Browser();
        foreach (var path in new[] { "/login", "/nothing", "/api/health", "/css/mattransform.css" })
        {
            var headers = (await browser.GetAsync(path)).Headers;
            var policy = string.Join(' ', headers.GetValues("Content-Security-Policy"));
            Assert.Contains("script-src 'self'; style-src 'self'", policy, StringComparison.Ordinal);
            Assert.DoesNotContain("unsafe", policy, StringComparison.Ordinal);
            Assert.Equal(["DENY"], headers.GetValues("X-Frame-Options"));
            Assert.Equal(["nosniff"], headers.GetValues("X-Content-Type-Options"));
            Assert.False(headers.Contains("Server"));
        }
    }

    [DbFact]
    public async Task What_somebody_saw_does_not_come_back_out_of_a_cache()
    {
        using var browser = await app.BrowserAsync(await app.AddPersonAsync("Cache"));
        Assert.True((await browser.GetAsync("/account")).Headers.CacheControl!.NoStore);
        Assert.True((await browser.GetAsync("/js/app.js?v=1")).Headers.CacheControl!.MaxAge > TimeSpan.FromDays(300));
        Assert.True((await browser.GetAsync("/js/app.js")).Headers.CacheControl!.NoCache);
    }

    [DbFact]
    public async Task A_page_that_does_not_exist_says_so_without_the_cause()
    {
        using var browser = await app.BrowserAsync(await app.AddPersonAsync("Missing"));
        var answer = await browser.GetAsync("/nothing/here");
        Assert.Equal(HttpStatusCode.NotFound, answer.Status);
        Assert.Contains("Diese Seite gibt es nicht", answer.Text, StringComparison.Ordinal);
        Assert.Contains("Zur Startseite", answer.Text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task A_page_that_failed_can_be_opened_again_without_sending_anything()
    {
        using var browser = await app.BrowserAsync(await app.AddPersonAsync("Failed"));
        var answer = await browser.PostAsync("/account/sessions?x=1&handler=End", ("id", "1"));
        Assert.Equal(HttpStatusCode.BadRequest, answer.Status);
        Assert.Contains("href=\"/account/sessions?x=1\"", answer.Html, StringComparison.Ordinal);
        Assert.Contains("Noch einmal öffnen", answer.Text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task The_language_is_that_of_the_browser_until_somebody_chooses()
    {
        await app.AddPersonAsync("Speaker");
        using var browser = app.Browser();
        Assert.Contains("Angemeldet bleiben", (await browser.GetAsync("/login")).Text, StringComparison.Ordinal);
        Assert.Contains("Stay signed in", (await browser.GetAsync("/login", ("Accept-Language", "fr;q=0.9, en-GB;q=0.8"))).Text, StringComparison.Ordinal);

        var token = await browser.TokenAsync("/login");
        Assert.Equal("/login", (await browser.PostAsync("/language", token, ("language", "en"), ("returnUrl", "/login"))).Location);
        Assert.Contains("Stay signed in", (await browser.GetAsync("/login")).Text, StringComparison.Ordinal);
        Assert.Equal("/", (await browser.PostAsync("/language", token, ("language", "de"), ("returnUrl", "//example.com"))).Location);
    }

    [DbFact]
    public async Task The_health_check_names_the_version()
    {
        using var browser = app.Browser();
        var answer = await browser.GetAsync(Health.Path);
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Equal($$"""{"status":"ok","version":"{{AppVersion.Current}}"}""", answer.Html);
    }

    [Theory]
    [InlineData(0, "Home.Evening")]
    [InlineData(4, "Home.Evening")]
    [InlineData(5, "Home.Morning")]
    [InlineData(10, "Home.Morning")]
    [InlineData(11, "Home.Day")]
    [InlineData(17, "Home.Day")]
    [InlineData(18, "Home.Evening")]
    [InlineData(23, "Home.Evening")]
    public void The_greeting_fits_the_time_of_day(int hour, string key) => Assert.Equal(key, IndexModel.GreetingAt(hour));
}

/// <summary>What is left when the database goes away.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class OutageTests(TestApp app) : IClassFixture<TestApp>
{
    [DbFact]
    public async Task Without_its_database_the_app_still_answers_and_offers_the_same_page_again()
    {
        await app.LoseDatabaseAsync();
        using var browser = app.Browser();
        var answer = await browser.GetAsync("/login?returnUrl=%2Fabout");
        Assert.Equal(HttpStatusCode.InternalServerError, answer.Status);
        Assert.Contains("Da ist etwas schiefgegangen", answer.Text, StringComparison.Ordinal);
        Assert.Contains("href=\"/login?returnUrl=%2Fabout\"", answer.Html, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await browser.GetAsync(Health.Path)).Status);
    }
}
