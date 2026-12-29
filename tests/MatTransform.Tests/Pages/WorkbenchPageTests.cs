using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using MatTransform.Core.Accounts;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Core.Rights;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;
using MatTransform.Tests.Services.Targets;
using MatTransform.Tests.Support;
using MatTransform.Web.Pages.Workbench;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Tests.Pages;

/// <summary>The workbench the way a browser sees it.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class WorkbenchPageTests(SampleApp app) : IClassFixture<SampleApp>
{
    private static readonly byte[] List = Encoding.UTF8.GetBytes("Artikel-Nr.;Bezeichnung;Netto-EK;Farbe\nT-1;Hammer <500 g>;1,50 €;rot\nT-2;Zange;auf Anfrage;blau\nT-3;Bohrer;1.249,00 €;rot\n");

    [DbFact]
    public async Task From_the_upload_to_the_first_field()
    {
        var person = await PersonAsync();
        using var browser = await app.BrowserAsync(person);
        var here = (await browser.UploadAsync("/", ("lindvogel_preise.csv", List))).Location!;
        Assert.EndsWith("?go=1", here, StringComparison.Ordinal);
        await app.WorkAsync("files");
        var choose = (await browser.GetAsync(here)).Location!;
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync(here[..^5])).Status); // whoever comes back to the delivery stays there

        var page = await browser.GetAsync(choose);
        Assert.Equal(["Lindvogel"], page.Values("Name"));
        var refused = await browser.FillAsync(choose, ("Name", " "));
        Assert.Contains("Der Lieferant fehlt noch.", refused.Text, StringComparison.Ordinal);
        var bench = (await browser.FillAsync(choose, ("Name", "Lindvogel " + person.Id))).Location!;
        Assert.Matches("^/workbench/[0-9]+/fields$", bench);
        Assert.StartsWith("/deliveries/", (await browser.GetAsync(choose)).Location, StringComparison.Ordinal); // it has a profile now

        var delivery = await browser.GetAsync(here[..^5]);
        Assert.Contains("Weiter einrichten", delivery.Text, StringComparison.Ordinal);
        Assert.Contains(bench[..^7], delivery.Html, StringComparison.Ordinal);
        Assert.Contains("Angefangen: ", (await browser.GetAsync("/")).Text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task A_field_shows_its_error_and_a_step_solves_it()
    {
        var (browser, bench, _) = await BeginAsync();
        using var _1 = browser;
        var page = await browser.GetAsync(bench + "/fields/price_net");
        Assert.Contains("„auf Anfrage“ ist keine Zahl", page.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("<500 g>", page.Html, StringComparison.Ordinal);
        Assert.Contains("Hammer <500 g>", page.Text, StringComparison.Ordinal);

        var token = await browser.TokenAsync(bench + "/fields/price_net");
        var revision = ("Revision", page.Values("Revision")[0]);
        var catalog = await browser.PostAsync(bench + "/fields/price_net?handler=Catalog", token, revision);
        Assert.Contains("Leeren, wenn …", catalog.Text, StringComparison.Ordinal);
        Assert.Contains("Fester Wert", catalog.Text, StringComparison.Ordinal);
        Assert.Contains("Gespeicherte Regel", catalog.Text, StringComparison.Ordinal);

        var asked = await browser.PostAsync(bench + "/fields/price_net?handler=Choose", token, revision, ("Offer", "EmptyWhen"));
        Assert.Contains("id=\"step-dialog\"", asked.Html, StringComparison.Ordinal);
        var missing = await browser.PostAsync(bench + "/fields/price_net?handler=Put", token, revision, ("Offer", "EmptyWhen"), ("Kind", "EmptyWhen"), ("Text", ""));
        Assert.Contains("is-invalid", missing.Html, StringComparison.Ordinal);
        var done = await browser.PostAsync(bench + "/fields/price_net?handler=Put", token, revision, ("Offer", "EmptyWhen"), ("Kind", "EmptyWhen"), ("Text", "auf Anfrage"));
        Assert.DoesNotContain("ist keine Zahl", done.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"step-dialog\"", done.Html, StringComparison.Ordinal);
        Assert.Equal("2", done.Values("Revision")[0]);

        var late = await browser.PostAsync(bench + "/fields/price_net?handler=Remove", token, revision, ("At", "0"));
        Assert.Contains("an anderer Stelle geändert", late.Text, StringComparison.Ordinal);
        Assert.Contains("Leeren, wenn", late.Text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task A_typed_number_counts_in_the_language_of_the_person()
    {
        var (browser, bench, id) = await BeginAsync("en");
        using var _ = browser;
        var token = await browser.TokenAsync(bench + "/fields/pack_size");
        await browser.PostAsync(bench + "/fields/pack_size?handler=Put", token, ("Revision", "1"), ("Offer", "FixedValue"), ("Kind", "FixedValue"), ("Text", "1,125.5"));
        var stored = await app.WithDbAsync(db => db.Drafts.AsNoTracking().SingleAsync(x => x.Id == id));
        var step = Assert.IsType<FixedValue>(ProfileEdit.StepsOf(stored.Content, "pack_size").Single());
        Assert.Equal(1125.5m, NumberReader.ReadTyped(step.Text)!.Value.Number);
        var opened = await browser.PostAsync(bench + "/fields/pack_size?handler=Open", token, ("Revision", "2"), ("At", StepKeys.Of([step])[0]));
        Assert.Contains("1125.5", opened.Values("Text"));
    }

    [DbFact]
    public async Task The_reading_and_the_supplier_are_changed_where_they_stand()
    {
        var (browser, bench, id) = await BeginAsync();
        using var _ = browser;
        var page = await browser.GetAsync(bench + "/reading");
        Assert.Contains("So wird gelesen", page.Text, StringComparison.Ordinal);
        var token = await browser.TokenAsync(bench + "/reading");
        var changed = await browser.PostAsync(bench + "/reading?handler=Reading", token, ("Revision", "1"), ("File.HeaderRow", "2"), ("File.Numbers", "English"));
        Assert.Contains("2 Zeilen", changed.Text, StringComparison.Ordinal);
        var stored = (await app.WithDbAsync(db => db.Drafts.AsNoTracking().SingleAsync(x => x.Id == id))).Content.Profile;
        Assert.Equal((2, NumberStyle.English), (stored.Reading.HeaderRow, stored.Numbers));
        await browser.PostAsync(bench + "/reading?handler=Reset", token, ("Revision", "2"));
        Assert.Equal(ReadOptions.Automatic, (await app.WithDbAsync(db => db.Drafts.AsNoTracking().SingleAsync(x => x.Id == id))).Content.Profile.Reading);
        var renamed = await browser.PostAsync(bench + "/reading?handler=Supplier", token, ("Revision", "3"), ("Name", ""));
        Assert.Contains("Der Lieferant fehlt noch.", renamed.Text, StringComparison.Ordinal);
    }

    /// <summary>One message that leads to the reading, instead of an error at every field.</summary>
    [DbFact]
    public async Task A_file_that_is_read_wrong_says_so_once()
    {
        var (browser, bench, id) = await BeginAsync();
        using var _ = browser;
        var token = await browser.TokenAsync(bench + "/reading");
        await browser.PostAsync(bench + "/fields/description?handler=Column", token, ("Revision", "1"), ("Source", "Bezeichnung")); // a person has decided it
        await browser.PostAsync(bench + "/fields/price_net?handler=Choose", token, ("Revision", "2"), ("Offer", nameof(TidySpaces)));
        await browser.PostAsync(bench + "/reading?handler=Reading", token, ("Revision", "3"), ("File.HeaderRow", "2"));
        await browser.GetAsync(bench + "/fields/price_net?handler=Numbers&open=true");
        var page = await browser.GetAsync(bench + "/fields/price_net");
        Assert.Contains("2 Spalten fehlen. Ist die Datei richtig eingelesen?", page.Text, StringComparison.Ordinal);
        Assert.Contains("id=\"read-wrong\"", page.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("read-wrong", (await browser.GetAsync(bench + "/reading")).Html, StringComparison.Ordinal);
        Assert.Equal("Netto-EK", ProfileEdit.ColumnOf((await app.WithDbAsync(db => db.Drafts.AsNoTracking().SingleAsync(x => x.Id == id))).Content.Profile, "price_net"));
    }

    [DbFact]
    public async Task The_end_of_the_way_and_the_delivery_say_the_same()
    {
        var (browser, bench, id) = await BeginAsync();
        using var _ = browser;
        var delivery = await app.WithDbAsync(db => db.Drafts.Where(x => x.Id == id).Select(x => x.DeliveryId).SingleAsync());
        var token = await browser.TokenAsync(bench + "/reading");
        var revision = 1;
        foreach (var (field, value) in new[] { ("pack_size", "1"), ("currency", "EUR"), ("tax_rate", "19") })
        {
            Assert.DoesNotContain("Nur dieses Feld", (await browser.GetAsync(bench + "/fields/price_net")).Text, StringComparison.Ordinal);
            await browser.PostAsync($"{bench}/fields/{field}?handler=Put", token, ("Revision", $"{revision++}"), ("Offer", nameof(FixedValue)), ("Kind", nameof(FixedValue)), ("Text", value));
        }

        await browser.GetAsync(bench + "/fields/price_net?handler=Numbers&open=true");
        var last = await browser.GetAsync(bench + "/fields/price_net");
        Assert.Contains("Nur dieses Feld hat noch einen Fehler.", last.Text, StringComparison.Ordinal);
        Assert.Contains("Noch frei: Farbe", last.Text, StringComparison.Ordinal);
        Assert.Matches("Angefangen: [0-9]+ von 27 Feldern, 1 mit Fehler", (await browser.GetAsync($"/deliveries/{delivery}")).Text);
        await browser.PostAsync($"{bench}/fields/price_net?handler=Put", token, ("Revision", $"{revision}"), ("Offer", nameof(EmptyWhen)), ("Kind", nameof(EmptyWhen)), ("Text", "auf Anfrage"));
        await browser.GetAsync(bench + "/fields/price_net?handler=Numbers&open=true");
        Assert.Contains("Kein Feld hat einen Fehler.", (await browser.GetAsync(bench + "/fields/supplier")).Text, StringComparison.Ordinal);
        Assert.DoesNotContain("mit Fehler", (await browser.GetAsync($"/deliveries/{delivery}")).Text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task A_list_without_any_price_never_looks_as_if_all_were_well()
    {
        var person = await PersonAsync();
        var draft = await app.BeginAsync(person, "list.csv", Encoding.UTF8.GetBytes("Artikel-Nr.;Bezeichnung;Währung;MwSt.;VPE\nT-1;Hammer;EUR;19;1\nT-2;Zange;EUR;19;1\n"), "Supplier " + person.Id);
        using var browser = await app.BrowserAsync(person);
        await browser.GetAsync($"/workbench/{draft}/output?handler=Numbers&open=true");
        var page = await browser.GetAsync($"/workbench/{draft}/output");
        Assert.Contains("Preis netto: noch nichts zugeordnet", page.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Keine Hinweise", page.Text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task Whoever_deletes_a_field_reads_first_which_profiles_use_it()
    {
        var (browser, bench, id) = await BeginAsync();
        using var _ = browser;
        var name = await app.WithDbAsync(db => db.Drafts.Where(x => x.Id == id).Select(x => x.Name).SingleAsync());
        using var admin = await app.BrowserAsync(await app.AddPersonAsync("Admin" + Guid.NewGuid().ToString("N")[..8], AppRole.Administrator));
        Assert.Contains($"„{name}“", WebUtility.HtmlDecode((await admin.GetAsync($"/targets/{app.Target}/fields/price_net")).Html), StringComparison.Ordinal);
        Assert.DoesNotContain(name, (await admin.GetAsync($"/targets/{app.Target}/fields/category")).Html, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task A_supplier_that_is_there_already_is_offered_at_once()
    {
        var (browser, bench, id) = await BeginAsync();
        using var _ = browser;
        var name = await app.WithDbAsync(db => db.Drafts.Where(x => x.Id == id).Select(x => x.Name).SingleAsync());
        await browser.UploadAsync("/", ("again.csv", List));
        await app.WorkAsync("files");
        var delivery = await app.WithDbAsync(db => db.Deliveries.MaxAsync(x => x.Id));
        var refused = await browser.FillAsync($"/import/{delivery}", ("Name", name.ToUpperInvariant()));
        Assert.Contains("Den Lieferanten gibt es schon.", refused.Text, StringComparison.Ordinal);
        Assert.Contains($"href=\"{bench}\"", refused.Html, StringComparison.Ordinal);
    }

    [DbTheory]
    [InlineData("/fields/nothing")]
    [InlineData("/fields/price_net?shape=nothing&row=99999")]
    [InlineData("/nothing")]
    [InlineData("/fields/all?row=-1")]
    public async Task An_address_that_somebody_made_up_shows_something_that_is_there(string address)
    {
        var (browser, bench, _) = await BeginAsync();
        using var _1 = browser;
        var answer = await browser.GetAsync(bench + address);
        Assert.True(answer.Status is HttpStatusCode.OK or HttpStatusCode.NotFound or HttpStatusCode.Redirect, $"{address}: {answer.Status}");
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("/workbench/999999")).Status);
    }

    /// <summary>What belonged to the old kind of file or the old sheet is dropped with it.</summary>
    [Fact]
    public void Another_kind_of_file_drops_the_options_of_the_old_one()
    {
        var now = new ReadOptions { Kind = FileKind.Excel, List = "Preise", HeaderRow = 4 };
        Assert.Equal(new ReadOptions { Kind = FileKind.Delimited }, new ReadingInput { Kind = FileKind.Delimited, List = "Preise", HeaderRow = 4 }.Over(now));
        Assert.Equal(new ReadOptions { Kind = FileKind.Excel, List = "Netto" }, new ReadingInput { Kind = FileKind.Excel, List = "Netto", HeaderRow = 4 }.Over(now));
        Assert.Equal(now with { HeaderRow = 5 }, new ReadingInput { Kind = FileKind.Excel, List = "Preise", HeaderRow = 5 }.Over(now));
        Assert.Equal('\t', new ReadingInput { Delimiter = "tab" }.Over(ReadOptions.Automatic).Delimiter);
    }

    private async Task<(Browser Browser, string Bench, long Id)> BeginAsync(string language = "de")
    {
        var person = await PersonAsync();
        var id = await app.BeginAsync(person, "list.csv", List, "Supplier " + person.Id);
        await app.WithDbAsync(db => db.Accounts.Where(x => x.Id == person.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.Language, language)));
        return (await app.BrowserAsync(person), $"/workbench/{id}", id);
    }

    private Task<Person> PersonAsync() => app.AddPersonAsync("Editor" + Guid.NewGuid().ToString("N")[..8], AppRole.Editor);
}
