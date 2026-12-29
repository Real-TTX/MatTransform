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
        Assert.Contains("Bearbeiter Prüfen, ausgeben und Profile ändern", (await theirs.GetAsync("/account")).Text, StringComparison.Ordinal); // at once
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
    public async Task Whoever_presses_save_once_more_overwrites_nothing_either()
    {
        var person = await app.AddPersonAsync("Press", AppRole.Editor);
        using var slow = await app.BrowserAsync(await app.AddPersonAsync("Press1", AppRole.Administrator));
        using var quick = await app.BrowserAsync(await app.AddPersonAsync("Press2", AppRole.Administrator));
        var page = "/settings/people/" + person.Id;

        // with a mistake in the form
        var open = await slow.GetAsync(page);
        await quick.FillAsync(page, ("Role", "Viewer"));
        var mistake = await slow.SendAsync(open, ("Name", ""));
        Assert.Contains("Gib einen Namen ein.", mistake.Text, StringComparison.Ordinal);
        Assert.Contains("gerade an anderer Stelle geändert", (await slow.SendAsync(mistake, ("Name", "Press"))).Text, StringComparison.Ordinal);
        Assert.Equal((AppRole.Viewer, false), await NowAsync());

        // and after the message that somebody was faster: the form then shows what holds now
        open = await slow.GetAsync(page);
        await quick.FillAsync(page, ("Role", "Checker"), ("Disabled", "true"));
        var told = await slow.SendAsync(open, ("Name", "Press Slow"));
        Assert.Contains("gerade an anderer Stelle geändert", told.Text, StringComparison.Ordinal);
        Assert.Equal("/settings/people", (await slow.SendAsync(told)).Location);
        Assert.Equal((AppRole.Checker, true), await NowAsync());

        async Task<(AppRole, bool)> NowAsync() => await app.WithDbAsync(db => db.Accounts.SingleAsync(x => x.Id == person.Id)) is var now ? (now.Role, now.Disabled) : default;
    }

    [DbFact]
    public async Task Helping_somebody_in_the_middle_of_a_change_keeps_what_was_typed()
    {
        var person = await app.AddPersonAsync("Typed");
        using (var theirs = await app.BrowserAsync(person))
        {
            await SecondFactor.TurnOnAsync(app, theirs);
        }

        using var admin = await app.BrowserAsync(await app.AddPersonAsync("Typist", AppRole.Administrator));
        var page = "/settings/people/" + person.Id;
        var open = await admin.GetAsync(page);
        var helped = await admin.SendToAsync(page + "?handler=NewPassword", open, ("Name", "Typed Neu"), ("Role", "Editor"));
        Assert.Contains("/reset?token=", helped.Html, StringComparison.Ordinal);
        Assert.Contains("value=\"Typed Neu\"", helped.Html, StringComparison.Ordinal);
        Assert.Matches("value=\"Editor\"[^>]* checked", helped.Html);

        helped = await admin.SendToAsync(page + "?handler=TurnOffTwoFactor", helped);
        Assert.Contains("data-toast=\"Der zweite Faktor ist aus.\"", helped.Html, StringComparison.Ordinal);
        Assert.Contains("value=\"Typed Neu\"", helped.Html, StringComparison.Ordinal);
        Assert.Equal("Typed", await NameAsync()); // nothing is saved yet
        Assert.Equal("/settings/people", (await admin.SendAsync(helped)).Location);
        Assert.Equal("Typed Neu", await NameAsync());

        // but not over what somebody else has changed before the help
        open = await admin.GetAsync(page);
        await admin.FillAsync(page, ("Name", "Typed Quick"));
        helped = await admin.SendToAsync(page + "?handler=TurnOffTwoFactor", open);
        Assert.Contains("gerade an anderer Stelle geändert", (await admin.SendAsync(helped)).Text, StringComparison.Ordinal);
        Assert.Equal("Typed Quick", await NameAsync());

        Task<string> NameAsync() => app.WithDbAsync(db => db.Accounts.Where(x => x.Id == person.Id).Select(x => x.Name).SingleAsync());
    }

    [DbFact]
    public async Task The_search_also_finds_who_is_invited()
    {
        using var admin = await app.BrowserAsync(await app.AddPersonAsync("Searcher", AppRole.Administrator));
        await admin.FillAsync("/settings/people/invite", ("Name", "Wanda Wartet"), ("Email", "guest@example.com"), ("Role", "Viewer"));
        foreach (var search in new[] { "wanda", "guest@" })
        {
            var found = (await admin.GetAsync("/settings/people?q=" + search)).Text;
            Assert.Contains("Wanda Wartet guest@example.com", found, StringComparison.Ordinal);
            Assert.DoesNotContain("Niemand gefunden", found, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("Eingeladen", (await admin.GetAsync("/settings/people?q=searcher")).Text, StringComparison.Ordinal);
        Assert.Contains("Niemand gefunden", (await admin.GetAsync("/settings/people?q=nobody-at-all")).Text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task What_no_name_can_have_in_it_finds_nobody_and_breaks_nothing()
    {
        using var admin = await app.BrowserAsync(await app.AddPersonAsync("Strange", AppRole.Administrator));
        foreach (var search in new[] { "%00", "Str%00ange", "%0a", "%25", "%5C", "%F0%9F%98%80" })
        {
            Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/settings/people?q=" + search)).Status);
        }

        using var stranger = app.Browser();
        foreach (var page in new[] { "/reset?token=%00", "/invitation/%01", "/login?returnUrl=%00" })
        {
            Assert.Equal(HttpStatusCode.OK, (await stranger.GetAsync(page)).Status);
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await stranger.PostAsync("/login", await stranger.TokenAsync("/login"), ("Email", "a\0b"), ("Password", "a"))).Status); // no form gets in with one
    }

    [DbFact]
    public async Task Nobody_changes_the_own_rights()
    {
        var self = await app.AddPersonAsync("Self", AppRole.Administrator);
        using var admin = await app.BrowserAsync(self);
        var page = "/settings/people/" + self.Id;
        Assert.Equal("/account", (await admin.GetAsync(page)).Location);
        var list = await admin.GetAsync("/settings/people?q=self@");
        Assert.Contains("Self Du self@example.com", list.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(page, list.Html, StringComparison.Ordinal);
        var token = await admin.TokenAsync("/account");
        foreach (var handler in new[] { "Save", "Delete", "NewPassword", "TurnOffTwoFactor" })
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
