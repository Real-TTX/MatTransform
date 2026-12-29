using System.Diagnostics;
using System.Net;
using MatTransform.Core;
using MatTransform.Core.Rights;
using MatTransform.Tests.Services.Accounts;
using MatTransform.Tests.Support;

namespace MatTransform.Tests.Pages;

[Collection(DatabaseCollection.Name)]
public sealed class ForgottenPasswordPageTests(MailApp app) : IClassFixture<MailApp>
{
    private const string New = "quite another one 7";

    [DbFact]
    public async Task The_link_leads_to_the_own_address_and_never_to_one_from_the_request()
    {
        var person = await app.AddPersonAsync("Forged");
        using var elsewhere = await app.BrowserAsync(person);
        using var browser = app.Browser();
        browser.Host = "falkner.example"; // whoever asks for the link writes this, and somebody else would click on it
        Assert.Equal("/forgot?sent=true", (await browser.FillAsync("/forgot", ("Email", person.Email))).Location);
        await app.WorkAsync();
        var letter = Assert.Single(app.Mail.To(person.Email));
        Assert.DoesNotContain("falkner", letter.Text + letter.Html, StringComparison.OrdinalIgnoreCase);

        browser.Host = null;
        var path = FakeMail.PathIn(letter, TestApp.PublicUrl);
        var refused = await browser.FillAsync(path, ("Password", "short"));
        Assert.Contains("Mindestens 10 Zeichen.", refused.Text, StringComparison.Ordinal);
        Assert.Contains($"name=\"returnUrl\" value=\"{path}\"", refused.Html, StringComparison.Ordinal); // whoever then takes the other language still has the link
        Assert.Equal("/", (await browser.FillAsync(path, ("Password", New))).Location);
        Assert.Contains("data-toast=\"Dein neues Passwort gilt.\"", (await browser.GetAsync("/")).Html, StringComparison.Ordinal);
        Assert.Equal("/login", (await elsewhere.GetAsync("/")).Location);

        using var second = app.Browser();
        var used = await second.GetAsync(path);
        Assert.Contains("Dieser Link gilt nicht mehr.", used.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("name=\"Password\"", used.Html, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task Every_address_gets_the_same_answer_after_the_same_time()
    {
        var person = await app.AddPersonAsync("Same");
        using var browser = app.Browser();
        var pages = new List<string>();
        foreach (var email in new[] { person.Email, "nobody@example.com", "" })
        {
            var started = Stopwatch.GetTimestamp();
            var answer = await browser.FillAsync("/forgot", ("Email", email));
            Assert.Equal("/forgot?sent=true", answer.Location);
            Assert.True(Stopwatch.GetElapsedTime(started) > TimeSpan.FromMilliseconds(590), email);
            pages.Add((await browser.GetAsync(answer.Location!)).Text);
        }

        Assert.Single(pages.Distinct());
        await app.WorkAsync();
        Assert.Empty(app.Mail.To("nobody@example.com"));
    }

    [DbFact]
    public async Task An_administrator_hands_over_a_link_that_is_shown_once()
    {
        var person = await app.AddPersonAsync("Handed");
        using var admin = await app.BrowserAsync(await app.AddPersonAsync("Hander", AppRole.Administrator));
        var page = "/settings/people/" + person.Id;
        var path = InvitationPageTests.LinkIn(await admin.PostAsync(page + "?handler=NewPassword", await admin.TokenAsync(page)), TestApp.PublicUrl + "/reset?token=");
        Assert.DoesNotContain("/reset?token=", (await admin.GetAsync(page)).Html, StringComparison.Ordinal);

        using var browser = app.Browser();
        Assert.Equal("/", (await browser.FillAsync(path, ("Password", New))).Location);
        app.Clock.Move(TimeSpan.FromMinutes(1));
        path = InvitationPageTests.LinkIn(await admin.PostAsync(page + "?handler=NewPassword", await admin.TokenAsync(page)), TestApp.PublicUrl + "/reset?token=");
        app.Clock.Move(TimeSpan.FromMinutes(61));
        Assert.Contains("gilt nicht mehr", (await browser.GetAsync(path)).Text, StringComparison.Ordinal);
    }
}

/// <summary>Where no mail gets out, nobody is asked for an address.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class ForgottenPasswordWithoutMailTests(TestApp app) : IClassFixture<TestApp>
{
    [DbFact]
    public async Task The_page_says_whom_to_ask()
    {
        using var browser = app.Browser();
        var page = await browser.GetAsync("/forgot");
        Assert.Contains("Bitte einen Verwalter um einen Link", page.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("name=\"Email\"", page.Html, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task Whoever_asks_for_too_many_mails_has_to_wait()
    {
        await app.AddPersonAsync("Many");
        using var browser = app.Browser();
        var token = await browser.TokenAsync("/login");
        var answers = new List<HttpStatusCode>();
        for (var i = 0; i <= Limits.MailsAMinute; i++)
        {
            answers.Add((await browser.PostAsync("/forgot", token, ("Email", "nobody@example.com"))).Status);
        }

        Assert.Equal([.. Enumerable.Repeat(HttpStatusCode.Redirect, Limits.MailsAMinute), HttpStatusCode.TooManyRequests], answers);
    }
}
