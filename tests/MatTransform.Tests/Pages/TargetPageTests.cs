using System.Net;
using MatTransform.Core.Rights;
using MatTransform.Tests.Services.Targets;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Tests.Pages;

[Collection(DatabaseCollection.Name)]
public sealed class TargetPageTests(SampleApp app) : IClassFixture<SampleApp>
{
    private string Target => $"/targets/{app.Target}";

    [DbFact]
    public async Task A_new_installation_shows_the_sample_with_its_fields_and_files()
    {
        using var viewer = await app.BrowserAsync(await app.AddPersonAsync("Looks"));
        Assert.Contains("Artikel für den Webshop 27 Felder · Webshop, Kasse, Archiv", (await viewer.GetAsync("/targets")).Text, StringComparison.Ordinal);
        var fields = (await viewer.GetAsync(Target)).Text;
        Assert.Contains("Felder 27", fields, StringComparison.Ordinal);
        Assert.Contains("Bestellnummer Pflicht sku Text", fields, StringComparison.Ordinal);
        Assert.Contains("Webshop CSV, 8 Felder", (await viewer.GetAsync(Target + "/outputs")).Text, StringComparison.Ordinal);
        Assert.Contains("Heißt genau wie das Feld", (await viewer.GetAsync(Target + "/words")).Text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task Who_may_only_look_gets_no_buttons_and_can_change_nothing()
    {
        using var viewer = await app.BrowserAsync(await app.AddPersonAsync("OnlyLooks", AppRole.Checker));
        foreach (var page in new[] { "/targets", Target, Target + "/words", Target + "/outputs", "/rules" })
        {
            var html = (await viewer.GetAsync(page)).Html;
            var main = html[html.IndexOf("<main", StringComparison.Ordinal)..];
            Assert.DoesNotContain("mat-btn--primary", main, StringComparison.Ordinal);
            Assert.DoesNotContain("mat-item__handle", main, StringComparison.Ordinal);
            Assert.DoesNotContain("/new", main, StringComparison.Ordinal);
            Assert.DoesNotContain("/fields/", main, StringComparison.Ordinal);
        }

        var token = await viewer.TokenAsync("/account");
        foreach (var page in new[] { Target, Target + "/words", Target + "/outputs" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync(page + "?handler=Order", token, ("Keys", "sku"), ("Seen", "x"))).Status);
        }
    }

    [DbFact]
    public async Task Two_people_can_change_two_fields_and_whoever_changes_the_same_one_is_told()
    {
        using var quick = await EditorAsync("Quick");
        using var slow = await EditorAsync("Slow");
        var (mine, theirs) = (await slow.GetAsync(Target + "/fields/mpn"), await slow.GetAsync(Target + "/fields/category"));
        Assert.Equal(Target, (await quick.FillAsync(Target + "/fields/category", ("Name", "Sortiment"))).Location);

        Assert.Equal(Target, (await slow.SendAsync(mine, ("Name", "Nummer des Herstellers"))).Location);
        var list = (await quick.GetAsync(Target)).Text;
        Assert.Contains("Nummer des Herstellers", list, StringComparison.Ordinal);
        Assert.Contains("Sortiment", list, StringComparison.Ordinal);

        var told = await slow.SendAsync(theirs, ("Name", "Gruppe"));
        Assert.Contains("Das hat gerade jemand anders geändert. Speichern überschreibt es. Neuen Stand laden", told.Text, StringComparison.Ordinal);
        Assert.Contains($"href=\"{Target}/fields/category\"", told.Html, StringComparison.Ordinal);
        Assert.Contains("data-changed=\"True\"", told.Html, StringComparison.Ordinal);
        Assert.Equal(["Gruppe"], told.Values("Name")); // what was typed is still there
        Assert.Equal(["Sortiment"], (await slow.GetAsync(Target + "/fields/category")).Values("Name"));
        Assert.Equal(Target, (await slow.SendAsync(told, ("Name", "Gruppe"))).Location);
    }

    [DbFact]
    public async Task Nothing_typed_is_lost_when_somebody_else_was_faster()
    {
        using var quick = await EditorAsync("Faster");
        using var slow = await EditorAsync("Slower");
        var word = await app.WithDbAsync(async db => (await db.Targets.SingleAsync(x => x.Id == app.Target)).Words.Rows.First(row => row.Word is not null).Key);
        foreach (var (page, field, list) in new[]
        {
            (Target + "/details", "Description", "/targets"),
            ($"{Target}/words/{word}", "Column", Target + "/words"),
            ($"{Target}/outputs/{await OutputAsync("cashdesk")}", "Description", Target + "/outputs"),
        })
        {
            var old = await slow.GetAsync(page);
            Assert.Equal(list, (await quick.FillAsync(page, (field, "Schnell"))).Location);
            var told = await slow.SendAsync(old, (field, "Langsam"));
            Assert.Contains("Speichern überschreibt es.", told.Text, StringComparison.Ordinal);
            Assert.Equal(["Langsam"], told.Values(field));
            Assert.Equal(["Schnell"], (await slow.GetAsync(page)).Values(field));
            Assert.Equal(list, (await slow.SendAsync(told)).Location);
            Assert.Equal(["Langsam"], (await slow.GetAsync(page)).Values(field));
        }
    }

    [DbFact]
    public async Task Save_and_next_goes_through_the_list()
    {
        using var editor = await EditorAsync("Next");
        var page = await editor.GetAsync(Target + "/fields/lead_days");
        Assert.Equal(Target + "/fields/weight_kg", (await editor.SendToAsync(Target + "/fields/lead_days?handler=SaveNext", page, ("Description", "Werktage"))).Location);
        Assert.Contains("data-toast=\"Feld gespeichert.\"", (await editor.GetAsync(Target + "/fields/weight_kg")).Html, StringComparison.Ordinal);
        Assert.DoesNotContain("SaveNext", (await editor.GetAsync(Target + "/fields/supplier")).Html, StringComparison.Ordinal); // the last one
    }

    [DbFact]
    public async Task What_is_wrong_stands_at_its_field_and_nothing_typed_is_lost()
    {
        using var editor = await EditorAsync("Wrong");
        var answer = await editor.FillAsync(Target + "/fields/unit", ("TechnicalName", "sku"), ("Description", "So bleibt es stehen."));
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Contains("data-changed=\"True\"", answer.Html, StringComparison.Ordinal);
        Assert.Matches("id=\"TechnicalName\"[^>]*aria-invalid=\"true\"", answer.Html);
        Assert.Equal(["sku", "So bleibt es stehen."], [.. answer.Values("TechnicalName"), .. answer.Values("Description")]);
        Assert.Contains("Der Name fehlt noch.", (await editor.FillAsync("/targets/new", ("Name", " "))).Text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task Whoever_deletes_a_field_reads_first_which_files_lose_it()
    {
        using var editor = await EditorAsync("Deletes");
        Assert.Contains("data-confirm=\"3 Ausgaben benutzen das Feld. Es fehlt dann dort.\"", (await editor.GetAsync(Target + "/fields/gtin")).Html, StringComparison.Ordinal);
        var page = Target + "/fields/tier5_price";
        Assert.Contains("data-confirm=\"Eine Ausgabe benutzt das Feld. Es fehlt dann dort.\"", (await editor.GetAsync(page)).Html, StringComparison.Ordinal);
        Assert.Equal(Target, (await editor.SendToAsync(page + "?handler=Delete", await editor.GetAsync(page))).Location);
        Assert.Equal(HttpStatusCode.NotFound, (await editor.GetAsync(page)).Status);
        Assert.DoesNotContain("tier5_price", (await editor.GetAsync($"{Target}/outputs/{await OutputAsync("archive1")}")).Html, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task A_list_is_sorted_by_hand_unless_somebody_else_was_faster()
    {
        using var editor = await EditorAsync("Sorts");
        var before = await editor.GetAsync(Target + "/words");
        var turned = before.Values("Keys").Reverse().ToArray();
        (string, string)[] sorted = [.. turned.Select(key => ("Keys", key))];
        Assert.Equal(turned, (await editor.SendAsync(before, sorted)).Values("Keys"));
        var late = await editor.SendAsync(before, [.. before.Values("Keys").Select(key => ("Keys", key))]);
        Assert.Contains("gerade an anderer Stelle geändert", late.Text, StringComparison.Ordinal);
        Assert.Equal(turned, late.Values("Keys"));
    }

    [DbFact]
    public async Task The_preview_is_the_file_in_each_format()
    {
        using var editor = await EditorAsync("Preview");
        foreach (var (key, name, part) in new[]
        {
            ("webshop1", ".csv", "F-4410;Ordner A4 breit, blau;Falkner;2000000000015;10;2,49;1;2027-01-15"),
            ("cashdesk", ".json", "\"name\": \"Ordner A4 breit, blau\","),
            ("archive1", ".xml", "<name>Ordner A4 breit, blau</name>"),
        })
        {
            var text = Untagged(await editor.GetAsync($"{Target}/outputs/{await OutputAsync(key)}"));
            Assert.Contains(part, text, StringComparison.Ordinal);
            Assert.Matches($"Lindvogel_[0-9-]+{name}", text);
        }
    }

    [DbFact]
    public async Task The_preview_follows_what_is_typed_and_says_what_is_wrong()
    {
        using var editor = await EditorAsync("Follows");
        var page = Target + "/outputs/new";
        var form = await editor.GetAsync(page);
        Assert.Equal(["sku", "name", "price_net"], form.Values("Fields"));
        Assert.Contains("sku|name|price_net", Untagged(await PreviewAsync(("Csv.Separator", "Bar"))), StringComparison.Ordinal);
        Assert.Contains("sku;-;name", Untagged(await PreviewAsync(("Csv.Separator", "Own"), ("Csv.OwnSeparator", ";-;"))), StringComparison.Ordinal);
        Assert.Contains("sku   name", Untagged(await PreviewAsync(("Csv.Separator", "Own"), ("Csv.OwnSeparator", "   "))), StringComparison.Ordinal); // blanks are a separator too
        Assert.Contains("Die Vorlage hat in Zeile 2 einen Fehler.", (await PreviewAsync(("Format", "Json"), ("Json.Within", "True"), ("Json.Template", "{\n  \"a\": "))).Text, StringComparison.Ordinal);
        Assert.Contains("\"stand\": [ { \"sku\": \"F-4410\"", Browser.Plain(Untagged(await PreviewAsync(("Format", "Json"), ("Json.Within", "True"), ("Json.Template", "{ \"stand\": [] }")))), StringComparison.Ordinal);

        var waiting = await PreviewAsync(("Csv.Separator", "Own"));
        Assert.Contains("data-keep=\"True\"", waiting.Html, StringComparison.Ordinal); // nothing is wrong yet: the last file stays
        Assert.DoesNotContain("tf-preview__problem", waiting.Html, StringComparison.Ordinal);

        var added = await editor.SendToAsync(page + "?handler=Add", form, ("Add", "gtin"));
        Assert.Equal(["sku", "name", "price_net", "gtin"], added.Values("Fields"));
        Assert.Equal(["sku", "price_net", "gtin"], (await editor.SendToAsync(page + "?handler=Remove", added, ("Remove", "name"))).Values("Fields"));
        Assert.Equal(["sku", "price_net"], (await editor.SendToAsync(page + "?handler=Preview", form, ("Fields", "sku"), ("Fields", "price_net"), ("Fields", "gone"))).Values("Fields"));

        Task<Answer> PreviewAsync(params (string, string)[] typed) => editor.SendToAsync(page + "?handler=Preview", form, typed);
    }

    [DbFact]
    public async Task What_cannot_be_written_is_not_saved()
    {
        using var editor = await EditorAsync("Broken");
        var answer = await editor.FillAsync(Target + "/outputs/new", ("Name", "Kaputt"), ("Format", "Json"), ("Json.Within", "True"), ("Json.Template", "{}"));
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Contains("In der Vorlage ist kein Platz für die Artikel.", answer.Text, StringComparison.Ordinal);
        Assert.Equal(["Kaputt"], answer.Values("Name"));
        Assert.False(await app.WithDbAsync(db => db.Outputs.AnyAsync(x => x.Name == "Kaputt")));
    }

    [DbFact]
    public async Task Everything_is_there_in_english()
    {
        using var editor = await EditorAsync("English");
        editor.SetCookie("mat_lang", "en");
        await editor.FillAsync("/account", ("Language", "en"));
        Assert.Contains("fields · Webshop", (await editor.GetAsync("/targets")).Text, StringComparison.Ordinal);
        Assert.Contains("Fields in the file", (await editor.GetAsync($"{Target}/outputs/{await OutputAsync("cashdesk")}")).Text, StringComparison.Ordinal);
    }

    /// <summary>The file on the page without its colours.</summary>
    private static string Untagged(Answer page) => WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(page.Html, "<[^>]+>", ""));

    private Task<long> OutputAsync(string key) => app.WithDbAsync(db => db.Outputs.Where(x => x.Key == key).Select(x => x.Id).SingleAsync());

    private async Task<Browser> EditorAsync(string name) => await app.BrowserAsync(await app.AddPersonAsync(name, AppRole.Editor));
}
