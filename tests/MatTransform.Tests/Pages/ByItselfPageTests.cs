using System.Net;
using System.Text;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Engine.Rules;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Tests.Pages;

/// <summary>What MatTransform has decided alone is said wherever somebody looks, and so is why it has not.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class ByItselfPageTests(TestApp app) : IClassFixture<TestApp>
{
    [DbFact]
    public async Task A_list_that_went_out_without_a_click_says_so_everywhere()
    {
        var known = await Known.BeginAsync(app);
        using var browser = await app.BrowserAsync(known.Person);
        Assert.DoesNotContain("von selbst", (await browser.GetAsync($"/deliveries/{known.First}")).Text, StringComparison.OrdinalIgnoreCase); // somebody has pressed the button
        Assert.DoesNotContain("von selbst", (await browser.GetAsync("/deliveries?q=" + Uri.EscapeDataString(known.Name))).Text, StringComparison.Ordinal);

        var second = await known.SendAsync(name: "februar.csv");
        Assert.Equal(DeliveryState.Done, second.State);
        var page = await browser.GetAsync($"/deliveries/{second.Id}");
        Assert.Contains("Von selbst ausgegeben, wie letztes Mal.", page.Text, StringComparison.Ordinal);
        Assert.Contains("40 Artikel von selbst ausgegeben", page.Text, StringComparison.Ordinal); // in the history
        Assert.Contains("Ausgegeben von selbst", (await browser.GetAsync("/deliveries?q=" + Uri.EscapeDataString(known.Name))).Text, StringComparison.Ordinal);
        var home = (await browser.GetAsync("/")).Text;
        Assert.Contains(known.Name + " von selbst · 40 Artikel an A februar.csv", home, StringComparison.Ordinal);
    }

    /// <summary>A wrong list has taught the profile a column, and somebody has saved another version since then. Only that person can say whether the column still counts.</summary>
    [DbFact]
    public async Task What_a_list_has_left_behind_is_said_once_with_a_way_there()
    {
        var known = await Known.BeginAsync(app);
        var wrong = await known.SendAsync(Known.List(known.Tag, heading: "price net"));
        await known.AnswerAsync(wrong.Id, new TypedAnswer("price", AnswerKind.Always, "price net"));
        await app.WorkAsync("files");
        await known.ChangeAsync(content => content with { AlwaysAsk = true });
        using var browser = await app.BrowserAsync(known.Person);
        var here = $"/deliveries/{wrong.Id}";
        var next = (await browser.PostAsync(here + "?handler=Delete", await browser.TokenAsync(here))).Location!;
        var page = await browser.GetAsync(next);
        Assert.Contains($"{known.Name} liest weiter aus „price net“, weil das Profil noch auf dieser Liste beruht. Profil ansehen", page.Text, StringComparison.Ordinal);
        Assert.Contains($"href=\"/profiles/{known.Profile}\"", page.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("liest weiter aus", (await browser.GetAsync(next)).Text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task What_became_of_files_that_came_together_is_said_as_soon_as_it_is_known()
    {
        var known = await Known.BeginAsync(app);
        using var browser = await app.BrowserAsync(known.Person);
        var here = (await browser.UploadAsync("/import", ("februar.csv", Encoding.UTF8.GetBytes(Known.List(known.Tag))), ("fremd.csv", Lists.Csv()))).Location!;
        Assert.Contains("2 Dateien importiert.", (await browser.GetAsync(here)).Text, StringComparison.Ordinal);
        await app.WorkAsync("files");
        Assert.Contains("2 Dateien importiert, 1 ging von selbst raus.", (await browser.GetAsync(here)).Text, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/deliveries?new=999999")).Status);
    }

    [DbFact]
    public async Task Two_waiting_lists_of_a_supplier_can_be_told_apart_and_the_gravest_reason_comes_first()
    {
        var known = await Known.BeginAsync(app);
        await known.SendAsync(Known.List(known.Tag, price: i => Known.Price(i, 100)), "juni.csv");
        await known.SendAsync(Known.List(known.Tag, 9), "juli.csv");
        await known.ChangeAsync(content => ProfileEdit.AddStep(content, "name", new PutInFront("Neu: "), out _));
        using var browser = await app.BrowserAsync(known.Person);
        var home = (await browser.GetAsync("/")).Text;
        Assert.Matches($"{known.Name} Preis netto ist rund 100-mal so hoch wie letztes Mal, z\\. B\\. [^ ]+ [0-9.,]+ statt [0-9,]+\\. juni\\.csv", home); // first the reason
        Assert.Contains(" juli.csv", home, StringComparison.Ordinal);
        Assert.DoesNotContain("steht ein anderer Artikel", home, StringComparison.Ordinal); // the names are other ones because of the profile
        Assert.Contains($"{known.Name} Neu gerechnet. {known.Name}.csv", home, StringComparison.Ordinal); // January itself, and nothing else is to be said about it
    }

    [DbFact]
    public async Task Whoever_finds_a_list_waiting_is_led_to_the_last_one()
    {
        var known = await Known.BeginAsync(app);
        var second = await known.SendAsync(Known.List(known.Tag, 41));
        await known.PutOutAsync(second.Id);
        var third = await known.SendAsync(); // January once more, and not the last one
        using var browser = await app.BrowserAsync(known.Person);
        var page = await browser.GetAsync($"/deliveries/{third.Id}");
        Assert.Equal(DeliveryState.Check, third.State);
        Assert.Contains("Noch nicht ausgegeben Diese Datei ging schon", page.Text, StringComparison.Ordinal);
        Assert.Contains($"href=\"/deliveries/{known.First}\">Diese Liste ansehen", page.Html, StringComparison.Ordinal); // a button of its own, beside the other one
        Assert.DoesNotContain("<p><a href", page.Html, StringComparison.Ordinal);
        Assert.Contains($"id=\"last\" href=\"/deliveries/{second.Id}\"", page.Html, StringComparison.Ordinal);

        await app.DeliveriesAsync(service => service.DeleteAsync(known.Person, known.First));
        page = await browser.GetAsync($"/deliveries/{third.Id}");
        Assert.Contains("Diese Datei ging schon", page.Text, StringComparison.Ordinal);
        Assert.DoesNotContain($"/deliveries/{known.First}\"", page.Html, StringComparison.Ordinal); // nobody is led to a list that is gone
    }

    [DbFact]
    public async Task A_reason_that_speaks_of_the_last_list_needs_no_second_button()
    {
        var known = await Known.BeginAsync(app);
        var arrival = await app.SendAsync(known.Person, ("mai.csv", Encoding.UTF8.GetBytes(Known.List(known.Tag, 41))), ("juni.csv", Encoding.UTF8.GetBytes(Known.List(known.Tag, 42))));
        await app.WorkAsync("files");
        using var browser = await app.BrowserAsync(known.Person);
        var page = await browser.GetAsync($"/deliveries/{arrival.Added[1]}");
        Assert.Contains("Kam zusammen mit „mai.csv“.", page.Text, StringComparison.Ordinal);
        Assert.Contains($"id=\"last\" href=\"/deliveries/{arrival.Added[0]}\"", page.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("Diese Liste ansehen", page.Text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task The_page_names_the_version_that_the_list_has_taught()
    {
        var known = await Known.BeginAsync(app);
        var second = await known.SendAsync(Known.List(known.Tag, heading: "price net"));
        await known.AnswerAsync(second.Id, new TypedAnswer("price", AnswerKind.Always, "price net"));
        await app.WorkAsync("files");
        using var browser = await app.BrowserAsync(known.Person);
        Assert.Contains("Profil, Fassung 2", (await browser.GetAsync($"/deliveries/{second.Id}")).Text, StringComparison.Ordinal);
    }

    /// <summary>Every row is called the same, so nothing can be compared, and the setting does not promise what never happens.</summary>
    [DbFact]
    public async Task A_supplier_whose_articles_cannot_be_told_apart_is_told_that_every_list_waits()
    {
        var known = await Known.BeginAsync(app, list: Same);
        var second = await known.SendAsync(Same(known.Tag));
        Assert.Equal((DeliveryState.Check, CheckCode.NothingToTell), (second.State, Assert.Single((await known.RunAsync(second.Id)).Reasons).Code));
        using var browser = await app.BrowserAsync(known.Person);
        const string Never = "Kein Feld unterscheidet die Artikel, darum wartet jede Liste.";
        Assert.Contains(Never, (await browser.GetAsync($"/profiles/{known.Profile}")).Text, StringComparison.Ordinal);
        var draft = (await app.OpenAsync(known.Person, second.Id)).Id;
        await app.OutputAsync(known.Person, draft);
        Assert.Contains(Never, (await browser.GetAsync($"/workbench/{draft}/output")).Text, StringComparison.Ordinal);

        var other = await Known.BeginAsync(app);
        Assert.DoesNotContain(Never, (await browser.GetAsync($"/profiles/{other.Profile}")).Text, StringComparison.Ordinal);

        static string Same(string tag) => Known.List(tag, sku: _ => "F-1", name: _ => "Artikel", price: _ => "9,90");
    }

    [DbFact]
    public async Task Whoever_was_overtaken_sees_both_sides_and_no_button_that_undoes_the_other_one()
    {
        var known = await Known.BeginAsync(app);
        var other = await app.AddPersonAsync("Berta" + known.Tag, AppRole.Editor);
        var mine = await app.ReopenAsync(known.Person, known.First);
        await (known with { Person = other }).ChangeAsync(content => content with { AlwaysAsk = true });
        await app.OutputAsync(known.Person, mine);
        using var browser = await app.BrowserAsync(known.Person);
        Assert.Contains($"href=\"/workbench/{mine}/compare\"", (await browser.GetAsync($"/workbench/{mine}/output")).Html, StringComparison.Ordinal);
        var page = await browser.GetAsync($"/workbench/{mine}/compare");
        foreach (var said in new[] { $"Fassung 2 ({other.Name})", "Deine Änderungen", known.Name, "2 Unterschiede", "Bezeichnung", "Zurück zur Werkbank" })
        {
            Assert.Contains(said, page.Text, StringComparison.Ordinal);
        }

        Assert.Contains($"href=\"/workbench/{mine}\"", page.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("handler=Restore", page.Html, StringComparison.Ordinal);
        using var stranger = await app.BrowserAsync(other);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/workbench/{mine}/compare")).Status);
    }

    [DbFact]
    public async Task Before_a_supplier_is_renamed_the_page_says_what_changes_with_it()
    {
        var known = await Known.BeginAsync(app);
        using var browser = await app.BrowserAsync(known.Person);
        var here = $"/profiles/{known.Profile}/details";
        Assert.DoesNotContain("Ein neuer Name", (await browser.GetAsync(here)).Text, StringComparison.Ordinal);
        Assert.DoesNotContain($"/profiles/{known.Profile}/versions/1", (await browser.GetAsync($"/profiles/{known.Profile}")).Html, StringComparison.Ordinal); // the only version leads nowhere
        await known.ChangeAsync(content => ProfileEdit.AddStep(content, "name", new FixedValue(known.Name), out _));
        Assert.Contains("Ein neuer Name ändert auch: Bezeichnung. Das wird Fassung 3.", (await browser.GetAsync(here)).Text, StringComparison.Ordinal);
        await browser.FillAsync(here, ("Name", "Tannhof " + known.Tag));
        Assert.Equal(3, await known.VersionAsync());
    }
}
