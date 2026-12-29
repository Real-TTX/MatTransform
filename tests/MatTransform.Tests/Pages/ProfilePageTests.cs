using System.Globalization;
using System.Net;
using System.Text;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Engine.Rules;
using MatTransform.Tests.Support;

namespace MatTransform.Tests.Pages;

/// <summary>The pages of the profiles and of a missing column, the way a browser sees them.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class ProfilePageTests(TestApp app) : IClassFixture<TestApp>
{
    [DbFact]
    public async Task The_page_of_a_profile_says_what_it_does_and_what_waits()
    {
        var known = await Known.BeginAsync(app);
        var few = await known.SendAsync(Known.List(known.Tag, 9), "wenige.csv");
        using var browser = await app.BrowserAsync(known.Person);
        var list = await browser.GetAsync("/profiles?q=" + known.Tag);
        Assert.Contains("1 Profil", list.Text, StringComparison.Ordinal);
        Assert.Contains("Heute, 40 Artikel", list.Text, StringComparison.Ordinal);
        Assert.Contains("Zu prüfen", list.Text, StringComparison.Ordinal);
        Assert.Contains("Nichts gefunden", (await browser.GetAsync("/profiles?q=nobody")).Text, StringComparison.Ordinal);

        var here = $"/profiles/{known.Profile}";
        var page = await browser.GetAsync(here);
        foreach (var said in new[] { "Fassung 1", "Offene Lieferung", "wenige.csv", "Name und Ziel", "4 von 8 Feldern gefüllt", "Von selbst ausgeben, wenn alles wie letztes Mal ist", "Alle Zeilen bleiben" })
        {
            Assert.Contains(said, page.Text, StringComparison.Ordinal);
        }

        var opened = (await browser.SendToAsync(here + "?handler=Open", page, ("Place", "output"))).Location!;
        Assert.EndsWith("/output", opened, StringComparison.Ordinal);
        Assert.Contains($"href=\"/deliveries/{few.Id}\"", page.Html, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("/profiles/999999")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync(here + "/versions/7")).Status);
    }

    [DbFact]
    public async Task What_happens_next_time_is_said_and_can_be_changed()
    {
        var known = await Known.BeginAsync(app);
        using var browser = await app.BrowserAsync(known.Person);
        var draft = (await app.OpenAsync(known.Person, known.First)).Id;
        await app.OutputAsync(known.Person, draft);
        var station = await browser.GetAsync($"/workbench/{draft}/output");
        Assert.Equal("false", Assert.Single(station.Values("AlwaysAsk")));
        await browser.SendToAsync($"/workbench/{draft}/output?handler=Outputs", station, ("AlwaysAsk", "true"));
        await app.OutputAsync(known.Person, draft);
        station = await browser.GetAsync($"/workbench/{draft}/output");
        Assert.Equal("true", Assert.Single(station.Values("AlwaysAsk")));
        Assert.Contains("1 Änderung", (await browser.GetAsync($"/profiles/{known.Profile}")).Text, StringComparison.Ordinal);
        await browser.SendAsync(station, ("putOut", "false"));
        await app.WorkAsync("files");
        Assert.Contains("Immer erst fragen", (await browser.GetAsync($"/profiles/{known.Profile}")).Text, StringComparison.Ordinal);
        Assert.Equal(DeliveryState.Check, (await known.SendAsync()).State);
    }

    [DbFact]
    public async Task A_version_is_compared_and_restored()
    {
        var known = await Known.BeginAsync(app);
        await known.ChangeAsync(content => ProfileEdit.AddStep(content, "name", new PutInFront("Neu: "), out _));
        using var browser = await app.BrowserAsync(known.Person);
        var here = $"/profiles/{known.Profile}/versions";
        Assert.Contains("Bezeichnung", (await browser.GetAsync(here)).Text, StringComparison.Ordinal);
        var page = await browser.GetAsync(here + "/1");
        Assert.Contains("Neu:", page.Text, StringComparison.Ordinal);
        Assert.Equal($"/profiles/{known.Profile}", (await browser.PostAsync(here + "/1?handler=Restore", await browser.TokenAsync(here + "/1"), ("wanted", page.Values("wanted")[0]), ("over", page.Values("over")[0]))).Location);
        Assert.Equal(3, await known.VersionAsync());

        // the page was open for a while, and the version that holds is another one by now
        var late = await browser.PostAsync(here + "/2?handler=Restore", await browser.TokenAsync(here + "/2"), ("wanted", "2"), ("over", "2"));
        Assert.Equal(HttpStatusCode.OK, late.Status);
        Assert.Contains("an anderer Stelle geändert", late.Text, StringComparison.Ordinal);
        Assert.Equal(3, await known.VersionAsync());
    }

    [DbFact]
    public async Task A_profile_is_copied_renamed_and_deleted()
    {
        var known = await Known.BeginAsync(app);
        using var browser = await app.BrowserAsync(known.Person);
        var page = await browser.GetAsync($"/profiles/{known.Profile}");
        var details = (await browser.SendToAsync($"/profiles/{known.Profile}?handler=Copy", page)).Location!;
        Assert.EndsWith("/details", details, StringComparison.Ordinal);
        var taken = await browser.FillAsync(details, ("Name", known.Name));
        Assert.Contains("is-invalid", taken.Html, StringComparison.Ordinal);
        var copy = (await browser.FillAsync(details, ("Name", "Tannhof " + known.Tag), ("Description", "Zweiter Katalog"))).Location!;
        page = await browser.GetAsync(copy);
        Assert.Contains("Zweiter Katalog", page.Text, StringComparison.Ordinal);
        Assert.Contains("Zum Ändern brauchst du eine Datei von diesem Lieferanten.", page.Text, StringComparison.Ordinal); // there is no list to open the workbench with
        Assert.Empty(page.Values("Place"));
        Assert.Equal("/profiles", (await browser.SendToAsync(copy + "?handler=Delete", page)).Location);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync(copy)).Status);
    }

    /// <summary>Looking is allowed, and what is not allowed is not there, not even for a request that somebody writes by hand.</summary>
    [DbFact]
    public async Task Whoever_may_not_change_profiles_sees_no_button_for_it()
    {
        var known = await Known.BeginAsync(app);
        await known.ChangeAsync(content => content with { AlwaysAsk = true });
        var here = $"/profiles/{known.Profile}";
        foreach (var role in new[] { AppRole.Checker, AppRole.Viewer })
        {
            using var browser = await app.BrowserAsync(await app.AddPersonAsync(role + known.Tag, role));
            var page = await browser.GetAsync(here);
            Assert.Equal((HttpStatusCode.OK, false, role == AppRole.Checker), (page.Status, page.Html.Contains("handler=Copy\"", StringComparison.Ordinal) && page.Html.Contains("id=\"copy\"", StringComparison.Ordinal), page.Html.Contains("/import?profile=", StringComparison.Ordinal)));
            Assert.DoesNotContain("id=\"restore\"", (await browser.GetAsync(here + "/versions/1")).Html, StringComparison.Ordinal);
            var token = await browser.TokenAsync("/account");
            Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsync(here + "?handler=Delete", token)).Status);
            Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsync(here + "/versions/1?handler=Restore", token, ("wanted", "1"), ("over", "2"))).Status);
        }

        Assert.Equal(2, await known.VersionAsync());
    }

    [DbFact]
    public async Task A_missing_column_is_answered_on_its_page()
    {
        var known = await Known.BeginAsync(app);
        var second = await known.SendAsync(Known.List(known.Tag, heading: "price net"), "umbenannt.csv");
        using var browser = await app.BrowserAsync(known.Person);
        Assert.Contains($"href=\"/deliveries/{second.Id}/question\"", (await browser.GetAsync("/")).Html, StringComparison.Ordinal);
        var here = $"/deliveries/{second.Id}/question";
        var page = await browser.GetAsync(here);
        Assert.Contains("Ist „price net“ jetzt das Feld „Preis netto“?", page.Text, StringComparison.Ordinal);
        Assert.Contains(Known.Price(1), page.Text, StringComparison.Ordinal);
        Assert.Contains("Wähle eine Spalte.", (await browser.SendAsync(page, ("Answers[0].Choice", "Other"), ("Answers[0].Other", "nowhere"))).Text, StringComparison.Ordinal);
        Assert.Equal(DeliveryState.Question, (await app.DeliveryAsync(second.Id)).State);

        using var checker = await app.BrowserAsync(await app.AddPersonAsync("Checks" + known.Tag, AppRole.Checker));
        var theirs = await checker.GetAsync(here);
        Assert.DoesNotContain("Always", theirs.Html, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Forbidden, (await checker.SendAsync(theirs, ("Answers[0].Choice", "Always"))).Status);
        Assert.Equal((DeliveryState.Question, 1), ((await app.DeliveryAsync(second.Id)).State, await known.VersionAsync()));

        Assert.StartsWith($"/deliveries/{second.Id}", (await browser.SendAsync(page)).Location, StringComparison.Ordinal);
        await app.WorkAsync("files");
        Assert.Equal((DeliveryState.Done, 2), ((await app.DeliveryAsync(second.Id)).State, await known.VersionAsync()));
        Assert.StartsWith($"/deliveries/{second.Id}", (await browser.GetAsync(here)).Location, StringComparison.Ordinal); // nothing is asked any more
    }

    /// <summary>Brought to the page of a supplier, a list belongs to that one; it only goes out by itself when MatTransform thinks so too.</summary>
    [DbFact]
    public async Task A_list_can_be_brought_to_its_supplier()
    {
        var known = await Known.BeginAsync(app);
        using var browser = await app.BrowserAsync(known.Person);
        var address = $"/import?profile={known.Profile.ToString(CultureInfo.InvariantCulture)}";
        Assert.Contains("Von " + known.Name, (await browser.GetAsync(address)).Text, StringComparison.Ordinal);
        await app.ForgetAsync();
        var sent = (await browser.UploadAsync(address, ("irgendwas.csv", Encoding.UTF8.GetBytes(Known.List(known.Tag))))).Location!;
        await app.WorkAsync("files");
        var delivery = await app.DeliveryAsync(long.Parse(sent.Split('?')[0].Split('/')[^1], CultureInfo.InvariantCulture));
        Assert.Equal((DeliveryState.Check, known.Profile), (delivery.State, delivery.ProfileId));
        Assert.Contains("von Hand gewählt", (await browser.GetAsync($"/deliveries/{delivery.Id}")).Text, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/import?profile=999999")).Status);
    }

    [DbFact]
    public async Task Files_that_have_gone_out_are_kept_or_replaced_by_a_person()
    {
        var known = await Known.BeginAsync(app);
        using var browser = await app.BrowserAsync(known.Person);
        var here = $"/deliveries/{(await known.SendAsync()).Id}";
        Assert.DoesNotContain("id=\"changed\"", (await browser.GetAsync(here)).Html, StringComparison.Ordinal);
        await known.ChangeAsync(content => ProfileEdit.AddStep(content, "name", new PutInFront("Neu: "), out _));
        var page = await browser.GetAsync(here);
        Assert.Contains("seitdem geändert", page.Text, StringComparison.Ordinal);
        Assert.Equal(here, (await browser.SubmitAsync(here + "?handler=Calculate", page)).Location);
        await app.WorkAsync("files");
        page = await browser.GetAsync(here);
        Assert.Contains("Alte Ausgabe behalten", page.Text, StringComparison.Ordinal);
        Assert.Contains("Zu prüfen", page.Text, StringComparison.Ordinal);
        Assert.Equal(here, (await browser.PostAsync(here + "?handler=Keep", await browser.TokenAsync(here))).Location);
        page = await browser.GetAsync(here);
        Assert.DoesNotContain("id=\"keep\"", page.Html, StringComparison.Ordinal);
        Assert.Contains("Ausgegeben", page.Text, StringComparison.Ordinal);
    }
}
