using MatTransform.Core.Accounts;
using MatTransform.Core.Rights;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Tests.Pages;

/// <summary>What one page leaves for the next one lies in a cookie, and several people may share a browser.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class NoteTests(TestApp app) : IClassFixture<TestApp>
{
    private const string Note = "mattransform.note";

    [DbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Whoever_signs_in_next_sees_nothing_of_whoever_was_there_before(bool signsOut)
    {
        var (first, second) = (await AddAsync(), await AddAsync());
        using var browser = app.Browser();
        var login = await browser.TokenAsync("/login");
        await SignInAsync(first);
        var token = await browser.TokenAsync("/account");

        // a secret never lies there
        var made = await browser.FillAsync("/settings/people/invite", ("Name", "Guest"), ("Email", "guest." + first.Email), ("Role", "Viewer"));
        Assert.Contains("/invitation/", made.Html, StringComparison.Ordinal);
        Assert.NotEmpty((await SecondFactor.TurnOnAsync(app, browser)).Codes);
        Assert.False(HasNote());

        // and a message goes with the one it was meant for
        await browser.PostAsync("/account", token, ("Name", first.Name));
        Assert.True(HasNote());
        if (signsOut)
        {
            await browser.PostAsync("/logout", token);
            Assert.False(HasNote());
        }

        await app.WithDbAsync(db => db.Sessions.Where(x => x.AccountId == first.Id).ExecuteDeleteAsync());
        await SignInAsync(second);
        Assert.False(HasNote());
        var home = await browser.GetAsync("/");
        Assert.Contains(second.Name, home.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("data-toast", home.Html, StringComparison.Ordinal);

        bool HasNote() => !string.IsNullOrEmpty(browser.Cookie(Note));

        async Task SignInAsync(Person person) => Assert.Equal("/", (await browser.PostAsync("/login", login, ("Email", person.Email), ("Password", TestApp.Password))).Location);
    }

    private Task<Person> AddAsync() => app.AddPersonAsync("Sharer" + Guid.NewGuid().ToString("N")[..6], AppRole.Administrator);
}
