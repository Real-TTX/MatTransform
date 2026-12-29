using System.Net;
using System.Text;
using MatTransform.Core.Accounts;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Core.Rules;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;
using MatTransform.Tests.Services.Targets;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Tests.Pages;

/// <summary>What the workbench says when it does not store something: the page shows what is stored, and what somebody has typed stays.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class WorkbenchRefusalTests(SampleApp app) : IClassFixture<SampleApp>
{
    private const string Price = "/fields/price_net", Late = "an anderer Stelle geändert";
    private static readonly byte[] List = Encoding.UTF8.GetBytes("Artikel-Nr.;Bezeichnung;Netto-EK;Farbe\nT-1;Hammer;1,50 €;rot\nT-2;Zange;auf Anfrage;blau\nT-3;Bohrer;1.249,00 €;rot\n");

    [DbFact]
    public async Task A_step_that_is_refused_stays_open_and_the_next_click_stores_it()
    {
        var (browser, bench, id, token) = await BeginAsync();
        using var _ = browser;
        await browser.PostAsync(bench + Price + "?handler=Choose", token, ("Revision", "1"), ("Offer", nameof(DigitsOnly)));
        (string, string)[] typed = [("Offer", nameof(EmptyWhen)), ("Kind", nameof(EmptyWhen)), ("Text", "Tagespreis")];
        var refused = await browser.PostAsync(bench + Price + "?handler=Put", [token, ("Revision", "1"), .. typed]);
        Assert.Contains("id=\"step-dialog\"", refused.Html, StringComparison.Ordinal);
        Assert.Contains("Tagespreis", refused.Values("Text"));
        Assert.Contains(Late, refused.Text, StringComparison.Ordinal);
        Assert.Contains("data-refused=\"True\"", refused.Html, StringComparison.Ordinal);
        var done = await browser.PostAsync(bench + Price + "?handler=Put", [token, ("Revision", refused.Values("Revision")[0]), .. typed]);
        Assert.DoesNotContain("id=\"step-dialog\"", done.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("data-refused=\"True\"", done.Html, StringComparison.Ordinal);
        Assert.Contains(new EmptyWhen("Tagespreis"), await StepsAsync(id));
    }

    [DbFact]
    public async Task One_step_too_many_is_refused_in_its_dialog()
    {
        var (browser, bench, id, token) = await BeginAsync();
        using var _ = browser;
        var full = Enumerable.Range(0, 300).Aggregate((await ContentAsync(id)), (content, i) => ProfileEdit.AddStep(content, "price_net", new EmptyWhen("n" + i), out int _));
        await app.WithDbAsync(async db =>
        {
            (await db.Drafts.SingleAsync(x => x.Id == id)).Content = full with { Profile = full.Profile with { Fields = [.. full.Profile.Fields.Select(field => field.FieldId == "price_net" ? field with { Steps = [.. field.Steps.TakeLast(300)] } : field with { Steps = [] })] } };
            return await db.SaveChangesAsync();
        });
        var refused = await browser.PostAsync(bench + Price + "?handler=Put", token, ("Revision", "1"), ("Offer", nameof(EmptyWhen)), ("Kind", nameof(EmptyWhen)), ("Text", "Tagespreis"));
        Assert.Contains("Tagespreis", refused.Values("Text"));
        Assert.Contains("300", refused.Text[refused.Text.IndexOf("Leeren, wenn …", StringComparison.Ordinal)..], StringComparison.Ordinal);
    }

    /// <summary>The first answer got lost on its way. The browser sends the change again and must not store it twice.</summary>
    [DbFact]
    public async Task A_change_that_is_sent_again_is_stored_once()
    {
        var (browser, bench, id, token) = await BeginAsync();
        using var _ = browser;
        (string, string)[] step = [token, ("Revision", "1"), ("Offer", nameof(DigitsOnly))];
        await browser.PostAsync(bench + Price + "?handler=Choose", step);
        browser.Headers["X-Again"] = "1";
        var again = await browser.PostAsync(bench + Price + "?handler=Choose", step);
        Assert.Contains("Hier steht, was gespeichert ist.", again.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(Late, again.Text, StringComparison.Ordinal);
        Assert.Single(await StepsAsync(id), one => one is DigitsOnly);

        (string, string)[] put = [token, ("Offer", nameof(EmptyWhen)), ("Kind", nameof(EmptyWhen)), ("Text", "Tagespreis")];
        await browser.PostAsync(bench + Price + "?handler=Put", [.. put, ("Revision", "2")]);
        again = await browser.PostAsync(bench + Price + "?handler=Put", [.. put, ("Revision", "2")]);
        Assert.Contains("Hier steht, was gespeichert ist.", again.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"step-dialog\"", again.Html, StringComparison.Ordinal);
        Assert.Single(await StepsAsync(id), one => one is EmptyWhen);
    }

    [DbFact]
    public async Task Two_quick_clicks_both_count_whatever_place_the_step_has_by_then()
    {
        var (browser, bench, id, token) = await BeginAsync();
        using var _ = browser;
        await browser.PostAsync(bench + Price + "?handler=Choose", token, ("Revision", "1"), ("Offer", nameof(DigitsOnly)));
        await browser.PostAsync(bench + Price + "?handler=Choose", token, ("Revision", "2"), ("Offer", nameof(TidySpaces)));
        var keys = StepKeys.Of(await StepsAsync(id));
        await browser.PostAsync(bench + Price + "?handler=Remove", token, ("Revision", "3"), ("At", keys[0]));
        await browser.PostAsync(bench + Price + "?handler=Switch", token, ("Revision", "4"), ("At", keys[2]));
        var left = await StepsAsync(id);
        Assert.Equal([keys[1], keys[2]], StepKeys.Of(left));
        Assert.Equal([false, true], left.Select(step => step.Off));

        var gone = await browser.PostAsync(bench + Price + "?handler=Remove", token, ("Revision", "5"), ("At", keys[0]));
        Assert.Contains(Late, gone.Text, StringComparison.Ordinal);
        var open = await browser.PostAsync(bench + Price + "?handler=Put", token, ("Revision", "5"), ("At", keys[0]), ("Offer", nameof(EmptyWhen)), ("Kind", nameof(EmptyWhen)), ("Text", "x"));
        Assert.Contains("Den Schritt gibt es nicht mehr.", open.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(keys[0], open.Values("At"));
    }

    [DbFact]
    public async Task A_name_that_is_taken_leads_to_the_profile_that_has_it()
    {
        var (browser, bench, id, token) = await BeginAsync();
        using var _ = browser;
        var person = await PersonAsync();
        var other = await app.BeginAsync(person, "other.csv", List, "Pellin " + person.Id);
        var refused = await browser.PostAsync(bench + "/reading?handler=Supplier", token, ("Revision", "1"), ("Name", "PELLIN " + person.Id));
        Assert.Contains("Den Lieferanten gibt es schon.", refused.Text, StringComparison.Ordinal);
        Assert.Contains($"href=\"/workbench/{other}\"", refused.Html, StringComparison.Ordinal);
        Assert.Contains("PELLIN " + person.Id, refused.Values("Name")); // to be corrected

        var late = await browser.PostAsync(bench + "/reading?handler=Reading", token, ("Revision", "7"), ("File.HeaderRow", "2"));
        Assert.Contains((await app.WithDbAsync(db => db.Drafts.Where(x => x.Id == id).Select(x => x.Name).SingleAsync())), late.Values("Name"));
    }

    [DbFact]
    public async Task A_click_in_an_old_table_does_not_move_the_headings_of_another_list()
    {
        var (browser, bench, id, token) = await BeginAsync();
        using var _ = browser;
        var page = await browser.GetAsync(bench + "/reading");
        var seen = page.Values("File.Seen")[0];
        await browser.PostAsync(bench + "/reading?handler=Reading", token, ("Revision", "1"), ("File.Delimiter", "comma"));
        var late = await browser.PostAsync(bench + "/reading?handler=Header", token, ("Revision", "2"), ("File.Seen", seen), ("File.HeaderRow", "2"));
        Assert.Contains(Late, late.Text, StringComparison.Ordinal);
        Assert.Null((await ContentAsync(id)).Profile.Reading.HeaderRow);
        await browser.PostAsync(bench + "/reading?handler=Header", token, ("Revision", "2"), ("File.Seen", late.Values("File.Seen")[0]), ("File.HeaderRow", "2"));
        await browser.PostAsync(bench + "/reading?handler=Reset", token, ("Revision", "3"));
        Assert.Null((await ContentAsync(id)).Profile.Reading.HeaderRow);
        await browser.PostAsync(bench + "/reading?handler=Header", token, ("Revision", "4"), ("File.Seen", ""), ("File.HeaderRow", "2"));
        Assert.Equal(2, (await ContentAsync(id)).Profile.Reading.HeaderRow);
    }

    [DbFact]
    public async Task A_field_that_does_not_exist_gets_nothing()
    {
        var (browser, bench, id, token) = await BeginAsync();
        using var _ = browser;
        var before = await ContentAsync(id);
        foreach (var address in new[] { "/fields/nothing?handler=Choose", "/fields/nothing?handler=Put", "/fields/nothing?handler=Here&shared=x", "/fields/nothing?handler=Column", "/reading?handler=Choose", "/reading?handler=Open", "/reading?handler=Put", "/reading?handler=Catalog" })
        {
            foreach (var offer in new[] { nameof(DigitsOnly), nameof(RoundTo) })
            {
                Assert.Equal(HttpStatusCode.NotFound, (await browser.PostAsync(bench + address, token, ("Revision", "1"), ("Offer", offer), ("Kind", offer), ("Places", "2"), ("At", "x"), ("Source", "Farbe"))).Status);
            }
        }

        Assert.Equal(EngineJsonOf(before), EngineJsonOf(await ContentAsync(id)));
    }

    [DbFact]
    public async Task A_target_without_fields_says_so()
    {
        var (browser, bench, id, _) = await BeginAsync();
        using var _1 = browser;
        await app.WithDbAsync(async db =>
        {
            db.Targets.Add(new() { Key = "empty", Name = "Leer", TechnicalName = "leer", NameKey = "leer" });
            var draft = await db.Drafts.SingleAsync(x => x.Id == id);
            draft.Content = draft.Content with { Target = "empty" };
            return await db.SaveChangesAsync();
        });
        foreach (var address in new[] { "", "/fields", "/fields/all", Price, "/reading" })
        {
            Assert.True((await browser.GetAsync(bench + address)).Status is HttpStatusCode.OK or HttpStatusCode.Redirect, address);
        }

        Assert.Contains("Das Ziel hat noch keine Felder. Zum Ziel", (await browser.GetAsync(bench + "/fields")).Text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task An_error_has_a_button_that_solves_it_with_one_click()
    {
        var (browser, bench, id, token) = await BeginAsync();
        using var _ = browser;
        var page = await browser.GetAsync(bench + Price);
        Assert.Contains("einmal keine Zahl, z. B. „auf Anfrage“", page.Text, StringComparison.Ordinal);
        var advice = System.Text.RegularExpressions.Regex.Matches(page.Html, "name=\"advice\" value=\"([^\"]+)\"")[1].Groups[1].Value; // behind the rule that leaves the row out
        var late = await browser.PostAsync(bench + Price + "?handler=Advise", token, ("Revision", "0"), ("advice", advice));
        Assert.Contains("an anderer Stelle geändert", late.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(await StepsAsync(id), step => step is EmptyWhen);
        var done = await browser.PostAsync(bench + Price + "?handler=Advise", token, ("Revision", "1"), ("advice", advice));
        Assert.DoesNotContain("id=\"step-dialog\"", done.Html, StringComparison.Ordinal);
        Assert.Contains(await StepsAsync(id), step => step is EmptyWhen { Text: "auf Anfrage" });
        Assert.DoesNotContain("keine Zahl", done.Text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task A_number_in_a_step_for_all_fields_means_the_same_for_everybody()
    {
        var (browser, bench, id, token) = await BeginAsync("en");
        using var _ = browser;
        await browser.PostAsync(bench + "/fields/all?handler=Put", token, ("Revision", "1"), ("Offer", nameof(WhenEmpty)), ("Kind", nameof(WhenEmpty)), ("Text", "1.125"));
        var step = Assert.IsType<WhenEmpty>(Assert.Single((await ContentAsync(id)).Profile.SharedSteps).Step);
        Assert.Equal(1.125m, NumberReader.ReadTyped(step.Text)!.Value.Number);
        var open = await browser.PostAsync(bench + "/fields/all?handler=Open", token, ("Revision", "2"), ("At", StepKeys.Of([step])[0]));
        Assert.Contains("1.125", open.Values("Text"));
    }

    private static string EngineJsonOf<T>(T content) => MatTransform.Core.Documents.EngineJson.Write(content);

    private Task<MatTransform.Core.Documents.ProfileContent> ContentAsync(long id) => app.WithDbAsync(db => db.Drafts.AsNoTracking().Where(x => x.Id == id).Select(x => x.Content).SingleAsync());

    private async Task<IReadOnlyList<Step>> StepsAsync(long id) => ProfileEdit.StepsOf(await ContentAsync(id), "price_net");

    private async Task<(Browser Browser, string Bench, long Id, (string Name, string Value) Token)> BeginAsync(string language = "de")
    {
        var person = await PersonAsync();
        var id = await app.BeginAsync(person, "list.csv", List, "Supplier " + person.Id);
        await app.WithDbAsync(db => db.Accounts.Where(x => x.Id == person.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.Language, language)));
        var browser = await app.BrowserAsync(person);
        return (browser, $"/workbench/{id}", id, await browser.TokenAsync($"/workbench/{id}{Price}"));
    }

    private Task<Person> PersonAsync() => app.AddPersonAsync("Editor" + Guid.NewGuid().ToString("N")[..8], AppRole.Editor);
}
