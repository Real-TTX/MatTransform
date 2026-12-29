using MatTransform.Tests.Support;

namespace MatTransform.Tests.Pages;

/// <summary>From an empty installation to the first person who is in.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class FirstStartTests(TestApp app) : IClassFixture<TestApp>
{
    [DbFact]
    public async Task The_first_person_sets_it_up_and_afterwards_the_door_is_closed()
    {
        using var browser = app.Browser();
        Assert.Equal("/login", (await browser.GetAsync("/")).Location);
        Assert.Equal("/register", (await browser.GetAsync("/login")).Location);

        // a mistake keeps what was written, only not the password
        var weak = await browser.FillAsync("/register", ("Name", "Jana Muster"), ("Email", "Jana@Example.com"), ("Password", "short"));
        Assert.Contains("Mindestens 10 Zeichen.", weak.Text, StringComparison.Ordinal);
        Assert.Contains("value=\"Jana Muster\"", weak.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("value=\"short\"", weak.Html, StringComparison.Ordinal);

        using var late = app.Browser();
        var token = await late.TokenAsync("/register");
        Assert.Equal("/", (await browser.FillAsync("/register", ("Name", "Jana Muster"), ("Email", "Jana@Example.com"), ("Password", TestApp.Password))).Location);
        Assert.Contains("Verwalter", (await browser.GetAsync("/account")).Text, StringComparison.Ordinal);

        Assert.Equal("/login", (await late.GetAsync("/register")).Location);
        Assert.Equal("/login", (await late.PostAsync("/register", token, ("Name", "Late"), ("Email", "late@example.com"), ("Password", TestApp.Password))).Location);

        // out, and in again with the address in another case
        Assert.Equal("/login", (await browser.PressAsync("/", "Abmelden")).Location);
        Assert.Equal("/login", (await browser.GetAsync("/")).Location);
        Assert.Equal("/", (await browser.FillAsync("/login", ("Email", "jana@example.COM"), ("Password", TestApp.Password))).Location);
        Assert.Contains(", Jana", (await browser.GetAsync("/")).Text, StringComparison.Ordinal);
    }
}
