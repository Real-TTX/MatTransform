using System.Net;
using MatTransform.Core.Rights;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Tests.Pages;

[Collection(DatabaseCollection.Name)]
public sealed class PeoplePageTests(TestApp app) : IClassFixture<TestApp>
{
    [DbFact]
    public async Task Only_administrators_see_the_settings_in_the_menu()
    {
        foreach (var role in Enum.GetValues<AppRole>())
        {
            using var browser = await app.BrowserAsync(await app.AddPersonAsync("Menu" + role, role));
            Assert.Equal(role == AppRole.Administrator, (await browser.GetAsync("/")).Html.Contains("href=\"/settings\"", StringComparison.Ordinal));
        }
    }

    [DbFact]
    public async Task A_person_is_found_changed_blocked_and_removed()
    {
        var person = await app.AddPersonAsync("Findus");
        using var theirs = await app.BrowserAsync(person);
        using var admin = await app.BrowserAsync(await app.AddPersonAsync("Changer", AppRole.Administrator));
        var found = await admin.GetAsync("/settings/people?q=findus@");
        Assert.Contains("1 von ", found.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Changer@example.com", found.Html.Split("<tbody>")[1].Split("</tbody>")[0], StringComparison.Ordinal);
        Assert.Contains("Niemand gefunden", (await admin.GetAsync("/settings/people?q=nobody-at-all")).Text, StringComparison.Ordinal);

        var page = "/settings/people/" + person.Id;
        Assert.Equal("/settings/people", (await admin.FillAsync(page, ("Name", "Findus Neu"), ("Role", "Editor"))).Location);
        Assert.Contains("Prüfen, ausgeben und Profile ändern", (await theirs.GetAsync("/account")).Text, StringComparison.Ordinal); // at once
        await admin.FillAsync(page, ("Disabled", "true"));
        Assert.Contains("Gesperrt", (await admin.GetAsync("/settings/people?q=findus")).Text, StringComparison.Ordinal);
        Assert.Equal("/login", (await theirs.GetAsync("/")).Location);

        Assert.Equal("/settings/people", (await admin.PostAsync(page + "?handler=Delete", await admin.TokenAsync(page))).Location);
        Assert.Contains("data-toast=\"Findus Neu ist entfernt.\"", (await admin.GetAsync("/settings/people")).Html, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync(page)).Status);
    }

    [DbFact]
    public async Task What_somebody_else_has_changed_in_the_meantime_is_not_overwritten()
    {
        var person = await app.AddPersonAsync("Twice");
        using var admin = await app.BrowserAsync(await app.AddPersonAsync("Slow", AppRole.Administrator));
        var page = "/settings/people/" + person.Id;
        await admin.FillAsync(page, ("Name", "Twice Quick"));
        Assert.Contains("gerade an anderer Stelle geändert", (await admin.FillAsync(page, ("Name", "Twice Slow"), ("Version", "1"))).Text, StringComparison.Ordinal);
        Assert.Equal("Twice Quick", await app.WithDbAsync(db => db.Accounts.Where(x => x.Id == person.Id).Select(x => x.Name).SingleAsync()));
    }

    [DbFact]
    public async Task Nobody_changes_the_own_rights()
    {
        var self = await app.AddPersonAsync("Self", AppRole.Administrator);
        using var admin = await app.BrowserAsync(self);
        var page = "/settings/people/" + self.Id;
        var answer = await admin.GetAsync(page);
        Assert.Contains("Das bist du.", answer.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("name=\"Role\"", answer.Html, StringComparison.Ordinal);
        var token = await admin.TokenAsync("/account");
        foreach (var handler in new[] { "Save", "Delete", "NewPassword", "RemoveTwoFactor" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsync($"{page}?handler={handler}", token, ("Role", "Viewer"), ("Name", "Self"), ("Email", self.Email))).Status);
        }
    }

    [DbFact]
    public async Task What_the_browser_sends_cannot_choose_another_role_than_there_is()
    {
        var person = await app.AddPersonAsync("Role");
        using var admin = await app.BrowserAsync(await app.AddPersonAsync("Roles", AppRole.Administrator));
        var page = "/settings/people/" + person.Id;
        foreach (var role in new[] { "Owner", "7", "" })
        {
            Assert.Equal(HttpStatusCode.OK, (await admin.FillAsync(page, ("Name", "Role"), ("Role", role))).Status);
        }

        Assert.Equal(AppRole.Viewer, await app.WithDbAsync(db => db.Accounts.Where(x => x.Id == person.Id).Select(x => x.Role).SingleAsync()));
    }
}
