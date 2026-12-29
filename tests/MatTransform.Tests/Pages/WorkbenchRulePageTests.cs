using System.Net;
using System.Text;
using MatTransform.Core.Accounts;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Core.Rules;
using MatTransform.Engine.Rules;
using MatTransform.Tests.Services.Targets;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Tests.Pages;

/// <summary>The stations for the rows and for the result the way a browser sees them.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class WorkbenchRulePageTests(SampleApp app) : IClassFixture<SampleApp>
{
    private const string Rows = "/rows", Result = "/result", Lost = "Hier steht, was gespeichert ist.", Late = "an anderer Stelle geändert";
    private static readonly byte[] List = Encoding.UTF8.GetBytes("Artikel-Nr.;Bezeichnung;Netto-EK;Farbe\nT-1;Hammer;1,50 €;rot\nT-2;Zange;auf Anfrage;\nT-1;Hammer neu;1.249,00 €;blau\n");

    [DbFact]
    public async Task A_rule_is_chosen_looked_at_and_stored()
    {
        var (browser, bench, id, token) = await BeginAsync();
        using var _ = browser;
        Assert.Contains("Noch keine Regel", (await browser.GetAsync(bench + Rows)).Text, StringComparison.Ordinal);
        var catalog = await browser.PostAsync(bench + Rows + "?handler=RuleCatalog", token, ("Revision", "1"));
        foreach (var offer in RowCatalog.For(RuleStage.Rows, inFile: true).Where(offer => offer.Rule is not SavedRowRule))
        {
            Assert.Contains($"value=\"{offer.Key}\"", catalog.Html, StringComparison.Ordinal);
            Assert.Contains("id=\"step-dialog\"", (await browser.PostAsync(bench + Rows + "?handler=RuleChoose", token, ("Revision", "1"), ("Offer", offer.Key))).Html, StringComparison.Ordinal);
        }

        (string, string)[] typed = [("Offer", nameof(DropWhen)), ("Kind", nameof(DropWhen)), ("Of", "Netto-EK"), ("Comparison", nameof(Comparison.Is)), ("Value", "auf anfrage")];
        var tried = await browser.PostAsync(bench + Rows + "?handler=RuleTry", [token, ("Revision", "1"), .. typed]);
        Assert.Contains("1 Zeile fällt weg", tried.Text, StringComparison.Ordinal);
        Assert.Contains("3 Zeilen geprüft", tried.Text, StringComparison.Ordinal);
        Assert.Empty((await ContentAsync(id)).Profile.RowRules);
        var done = await browser.PostAsync(bench + Rows + "?handler=RulePut", [token, ("Revision", "1"), .. typed]);
        Assert.DoesNotContain("id=\"step-dialog\"", done.Html, StringComparison.Ordinal);
        Assert.Equal([new DropWhen(new Condition("Netto-EK", Comparison.Is, "auf anfrage"))], (await ContentAsync(id)).Profile.RowRules);
        Assert.Contains("1 Zeile fällt weg", (await SettledAsync(browser, bench + Rows)).Text, StringComparison.Ordinal);
        Assert.Contains("1 weggelassen", (await SettledAsync(browser, bench + "/output")).Text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task What_is_missing_is_said_in_the_dialog()
    {
        var (browser, bench, id, token) = await BeginAsync();
        using var _ = browser;
        var refused = await browser.PostAsync(bench + Result + "?handler=RulePut", token, ("Revision", "1"), ("Offer", nameof(DropWhen)), ("Kind", nameof(DropWhen)), ("Of", "price_net"), ("Comparison", nameof(Comparison.IsLess)), ("Value", "viel"));
        Assert.Contains("id=\"step-dialog\"", refused.Html, StringComparison.Ordinal);
        Assert.Contains("viel", refused.Values("Value"));
        refused = await browser.PostAsync(bench + Rows + "?handler=RulePut", token, ("Revision", "1"), ("Offer", nameof(FillFromAbove)), ("Kind", nameof(FillFromAbove)));
        Assert.Contains("Wähle eine Spalte.", refused.Text, StringComparison.Ordinal);
        Assert.Empty((await ContentAsync(id)).Profile.RowRules.Concat((await ContentAsync(id)).Profile.ResultRules));
        Assert.Equal(HttpStatusCode.NotFound, (await browser.PostAsync(bench + Rows + "?handler=RulePut", token, ("Revision", "1"), ("Offer", "CodeRowRule"))).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.PostAsync(bench + "/fields/price_net?handler=RulePut", token, ("Revision", "1"), ("Offer", nameof(DropWhen)))).Status);
    }

    [DbFact]
    public async Task Of_two_people_the_second_one_is_told_and_keeps_what_was_typed()
    {
        var (browser, bench, id, token) = await BeginAsync();
        using var _ = browser;
        (string, string)[] fill = [token, ("Offer", nameof(FillFromAbove)), ("Kind", nameof(FillFromAbove)), ("Of", "Farbe")];
        await browser.PostAsync(bench + Rows + "?handler=RulePut", [.. fill, ("Revision", "1")]);
        var late = await browser.PostAsync(bench + Rows + "?handler=RulePut", token, ("Revision", "1"), ("Offer", nameof(DropRepeated)), ("Kind", nameof(DropRepeated)), ("Of", "Artikel-Nr."), ("Keep", nameof(Occurrence.First)));
        Assert.Contains(Late, late.Text, StringComparison.Ordinal);
        Assert.Contains("id=\"step-dialog\"", late.Html, StringComparison.Ordinal);
        Assert.Equal([new FillFromAbove("Farbe")], (await ContentAsync(id)).Profile.RowRules);
        var key = StepKeys.Of([new FillFromAbove("Farbe")])[0];
        await browser.PostAsync(bench + Rows + "?handler=RuleRemove", token, ("Revision", "2"), ("At", key));
        var gone = await browser.PostAsync(bench + Rows + "?handler=RulePut", [.. fill, ("Revision", "2"), ("At", key)]);
        Assert.Contains("Die Regel gibt es nicht mehr.", gone.Text, StringComparison.Ordinal);
        Assert.Empty((await ContentAsync(id)).Profile.RowRules);
    }

    [DbFact]
    public async Task A_rule_that_is_sent_again_is_stored_once()
    {
        var (browser, bench, id, token) = await BeginAsync();
        using var _ = browser;
        (string, string)[] rule = [token, ("Revision", "1"), ("Offer", nameof(FillFromAbove)), ("Kind", nameof(FillFromAbove)), ("Of", "Farbe")];
        await browser.PostAsync(bench + Rows + "?handler=RulePut", rule);
        browser.Headers["X-Again"] = "1";
        var again = await browser.PostAsync(bench + Rows + "?handler=RulePut", rule);
        Assert.Contains(Lost, again.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"step-dialog\"", again.Html, StringComparison.Ordinal);
        Assert.Single((await ContentAsync(id)).Profile.RowRules);

        // a solution too
        browser.Headers.Remove("X-Again");
        var page = await browser.GetAsync(bench + "/fields/price_net");
        var advice = System.Text.RegularExpressions.Regex.Matches(page.Html, "name=\"advice\" value=\"([^\"]+)\"")[0].Groups[1].Value;
        await browser.PostAsync(bench + "/fields/price_net?handler=Advise", token, ("Revision", "2"), ("advice", advice));
        Assert.Equal([new FillFromAbove("Farbe"), new DropWhen(new Condition("Netto-EK", Comparison.Is, "auf Anfrage"))], (await ContentAsync(id)).Profile.RowRules);
        browser.Headers["X-Again"] = "1";
        again = await browser.PostAsync(bench + "/fields/price_net?handler=Advise", token, ("Revision", "2"), ("advice", advice));
        Assert.Contains(Lost, again.Text, StringComparison.Ordinal);
        Assert.Equal(2, (await ContentAsync(id)).Profile.RowRules.Count);
    }

    [DbFact]
    public async Task A_rule_is_kept_with_what_was_typed_and_can_be_chosen_from_then_on()
    {
        var (browser, bench, id, token) = await BeginAsync();
        using var _ = browser;
        var ask = await browser.PostAsync(bench + Result + "?handler=RuleKeep", token, ("Revision", "1"), ("Offer", nameof(DropWhen)), ("Kind", nameof(DropWhen)), ("Of", "price_net"), ("Comparison", nameof(Comparison.IsLess)), ("Value", "2,5"));
        var name = "Kleinkram " + id;
        var key = StepKeys.Of((await ContentAsync(id)).Profile.ResultRules)[0];
        Assert.Contains("id=\"keep-dialog\"", ask.Html, StringComparison.Ordinal);
        var refused = await browser.PostAsync(bench + Result + "?handler=RuleKept", token, ("Revision", "2"), ("At", key), ("Name", " "));
        Assert.Contains("id=\"keep-dialog\"", refused.Html, StringComparison.Ordinal);
        var kept = await browser.PostAsync(bench + Result + "?handler=RuleKept", token, ("Revision", "2"), ("At", key), ("Name", name));
        Assert.Contains(name, kept.Text, StringComparison.Ordinal);
        var rule = await app.WithDbAsync(db => db.Rules.AsNoTracking().SingleAsync(x => x.Name == name));
        Assert.Equal([new SavedRowRule(rule.Key)], (await ContentAsync(id)).Profile.ResultRules);
        var choose = await browser.PostAsync(bench + Result + "?handler=RuleChoose", token, ("Revision", "3"), ("Offer", nameof(SavedRowRule)));
        Assert.Contains($"data-value=\"{rule.Key}\"", choose.Html, StringComparison.Ordinal);

        // it says what it does, and there is a way to it
        Assert.Contains("wenn Preis netto kleiner als 2,5 ist · gespeichert", (await browser.GetAsync(bench + Result)).Text, StringComparison.Ordinal);
        var open = await browser.PostAsync(bench + Result + "?handler=RuleOpen", token, ("Revision", "3"), ("At", StepKeys.Of([new SavedRowRule(rule.Key)])[0]));
        Assert.Contains("Zeile weglassen, wenn Preis netto kleiner als 2,5 ist", open.Text, StringComparison.Ordinal);
        Assert.Contains($"href=\"/rules/{rule.Id}\"", open.Html, StringComparison.Ordinal);
        Assert.Contains("Zeile weglassen, wenn Preis netto kleiner als 2,5 ist", (await browser.GetAsync("/rules")).Text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task A_name_is_proposed_for_what_is_kept()
    {
        var (browser, bench, _, token) = await BeginAsync();
        using var _ = browser;
        var ask = await browser.PostAsync(bench + Rows + "?handler=RuleKeep", token, ("Revision", "1"), ("Offer", nameof(DropWhen)), ("Of", "Farbe"), ("Comparison", nameof(Comparison.IsEmpty)));
        Assert.Equal(["Zeile weglassen, wenn Farbe leer ist"], ask.Values("Name"));
        await browser.PostAsync(bench + "/fields/name?handler=Choose", token, ("Revision", "2"), ("Offer", nameof(TidySpaces)));
        ask = await browser.PostAsync(bench + "/fields/name?handler=Keep", token, ("Revision", "3"));
        Assert.Equal(["Leerzeichen aufräumen"], ask.Values("Name"));
    }

    /// <summary>Whoever adds a rule sees the rows that it hits. A rule that hits none changes nothing on the page.</summary>
    [DbFact]
    public async Task After_a_rule_is_added_the_rows_that_it_leaves_out_are_shown()
    {
        var (browser, bench, _, token) = await BeginAsync();
        using var _ = browser;
        await SettledAsync(browser, bench + Rows);
        var none = await browser.PostAsync(bench + Rows + "?handler=RulePut", token, ("Revision", "1"), ("Offer", nameof(DropWhen)), ("Of", "Farbe"), ("Comparison", nameof(Comparison.Is)), ("Value", "grün"));
        Assert.Contains($"data-bench=\"{bench}/rows\"", none.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"show-All\"", none.Html, StringComparison.Ordinal); // there is only one kind of row
        var left = await browser.PostAsync(bench + Rows + "?handler=RulePut", token, ("Revision", "2"), ("Offer", nameof(DropWhen)), ("Of", "Farbe"), ("Comparison", nameof(Comparison.Is)), ("Value", "blau"));
        Assert.Contains($"data-bench=\"{bench}/rows?shape=left\"", left.Html, StringComparison.Ordinal);
        Assert.Contains("Alle 3", left.Text, StringComparison.Ordinal);
        Assert.Contains("Weggelassen 1", left.Text, StringComparison.Ordinal);
        Assert.Contains("id=\"row-4\"", left.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"row-2\"", left.Html, StringComparison.Ordinal);
        Assert.Contains("id=\"row-2\"", (await browser.GetAsync(bench + Rows)).Html, StringComparison.Ordinal);
        var notes = await browser.PostAsync(bench + Rows + "?handler=RulePut", token, ("Revision", "3"), ("Offer", nameof(ReportWhen)), ("Of", "Farbe"), ("Comparison", nameof(Comparison.Is)), ("Value", "rot"));
        Assert.Contains($"data-bench=\"{bench}/rows?shape=notes\"", notes.Html, StringComparison.Ordinal);
        Assert.Contains("Hinweis wenn Farbe „rot“ ist", notes.Text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task The_form_helps_with_the_value()
    {
        var (browser, bench, id, token) = await BeginAsync("Artikel-Nr.;Bezeichnung;Netto-EK;Zustand\n1;A;1,50 €;Auslauf\n2;B;2,50 €;Auslauf\n3;C;3,50 €;neu\n4;D;4,50 €;neu\n5;E;5,50 €;neu\n");
        using var _ = browser;
        var typed = await TryAsync(Rows, "Zustand", Comparison.Is, "Auslaufartikel");
        Assert.Contains("Häufig: neu 3 Auslauf 2", typed.Text, StringComparison.Ordinal);
        Assert.Contains("data-fill=\"Value\" data-value=\"Auslauf\"", typed.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("Häufig:", (await TryAsync(Rows, "Zustand", Comparison.Is, "Auslauf")).Text, StringComparison.Ordinal);
        Assert.Contains("Gelesen als 1249", (await TryAsync(Rows, "Netto-EK", Comparison.IsGreater, "1.249")).Text.Replace("1.249 ", "1249 ", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains("Keine Zeile bleibt übrig", (await TryAsync(Rows, "Zustand", Comparison.IsNotEmpty, "")).Text, StringComparison.Ordinal);
        Assert.Contains("„Farbe“ fehlt in dieser Datei.", (await TryAsync(Rows, "Farbe", Comparison.Is, "rot")).Text, StringComparison.Ordinal);
        Assert.Empty((await ContentAsync(id)).Profile.RowRules);

        Task<Answer> TryAsync(string station, string of, Comparison comparison, string value) =>
            browser.PostAsync(bench + station + "?handler=RuleTry", token, ("Revision", "1"), ("Offer", nameof(DropWhen)), ("Of", of), ("Comparison", comparison.ToString()), ("Value", value));
    }

    [DbFact]
    public async Task Of_duplicates_the_row_that_stays_is_shown_too()
    {
        var (browser, bench, _, token) = await BeginAsync();
        using var _ = browser;
        var tried = await browser.PostAsync(bench + Rows + "?handler=RuleTry", token, ("Revision", "1"), ("Offer", nameof(DropRepeated)), ("Of", "Artikel-Nr."), ("Keep", nameof(Occurrence.Last)));
        Assert.Contains("Es bleibt Zeile 4", tried.Text, StringComparison.Ordinal);
        Assert.Contains("1.249,00 €", tried.Text, StringComparison.Ordinal);
    }

    /// <summary>A column whose value stands only at the first article of each group gets a word and a way to the rule. One with notes does not.</summary>
    [DbFact]
    public async Task A_column_with_groups_can_be_filled_from_its_field()
    {
        var (browser, bench, id, token) = await BeginAsync("Artikel-Nr.;Bezeichnung;Netto-EK;Marke;Einheit\n1;A;1;Falkner;\n2;B;1;;\n3;C;1;;\n4;D;1;Pellin;Stk\n5;E;1;;\n6;F;1;;Stk\n7;G;1;;\n");
        using var _ = browser;
        const string Ask = "Steht der Wert nur in der ersten Zeile jeder Gruppe?";
        Assert.DoesNotContain(Ask, (await browser.GetAsync(bench + "/fields/unit")).Text, StringComparison.Ordinal);
        Assert.Contains(Ask, (await browser.GetAsync(bench + "/fields/brand")).Text, StringComparison.Ordinal);
        var form = await browser.PostAsync(bench + "/fields/brand?handler=Fill", token, ("Revision", "1"));
        Assert.Contains($"data-bench=\"{bench}/rows\"", form.Html, StringComparison.Ordinal);
        Assert.Contains("Marke", form.Values("Of"));
        Assert.Contains(nameof(FillFromAbove), form.Values("Offer"));
        Assert.Empty((await ContentAsync(id)).Profile.RowRules);
        await browser.PostAsync(bench + Rows + "?handler=RulePut", token, ("Revision", "1"), ("Offer", nameof(FillFromAbove)), ("Of", "Marke"));
        Assert.DoesNotContain(Ask, (await browser.GetAsync(bench + "/fields/brand")).Text, StringComparison.Ordinal);
    }

    /// <summary>A rule for the result speaks of the fields of its target.</summary>
    [DbFact]
    public async Task Only_rules_that_belong_here_are_offered()
    {
        var (browser, bench, id, token) = await BeginAsync();
        using var _ = browser;
        var other = await app.TargetAsync();
        var keys = await app.WithDbAsync(async db =>
        {
            var strange = db.Rules.Add(new SavedRule { Name = "Fremd " + id, NameKey = "FREMD " + id, Stage = RuleStage.Result, TargetId = db.Targets.Single(x => x.Key == other).Id, Content = new RuleContent(null, new DropRepeated("sku", Occurrence.Last)) }).Entity;
            var rows = db.Rules.Add(new SavedRule { Name = "Zeilen " + id, NameKey = "ZEILEN " + id, Stage = RuleStage.Rows, Content = new RuleContent(null, new FillFromAbove("Farbe")) }).Entity;
            await db.SaveChangesAsync();
            return (Strange: strange.Key, Rows: rows.Key);
        });
        var html = (await browser.PostAsync(bench + Result + "?handler=RuleChoose", token, ("Revision", "1"), ("Offer", nameof(SavedRowRule)))).Html;
        Assert.DoesNotContain($"data-value=\"{keys.Strange}\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain($"data-value=\"{keys.Rows}\"", html, StringComparison.Ordinal);
        html = (await browser.PostAsync(bench + Rows + "?handler=RuleChoose", token, ("Revision", "1"), ("Offer", nameof(SavedRowRule)))).Html;
        Assert.Contains($"data-value=\"{keys.Rows}\"", html, StringComparison.Ordinal);
    }

    /// <summary>The page once all rows are counted.</summary>
    private static async Task<Answer> SettledAsync(Browser browser, string address)
    {
        for (var i = 0; ; i++)
        {
            var page = await browser.GetAsync(address);
            if (!page.Text.Contains("Wird gezählt", StringComparison.Ordinal) || i > 50)
            {
                return page;
            }

            await Task.Delay(50);
        }
    }

    private Task<ProfileContent> ContentAsync(long id) => app.WithDbAsync(db => db.Drafts.AsNoTracking().Where(x => x.Id == id).Select(x => x.Content).SingleAsync());

    private async Task<(Browser Browser, string Bench, long Id, (string Name, string Value) Token)> BeginAsync(string? list = null)
    {
        var person = await app.AddPersonAsync("Rows" + Guid.NewGuid().ToString("N")[..8], AppRole.Editor);
        var id = await app.BeginAsync(person, "list.csv", list is null ? List : Encoding.UTF8.GetBytes(list), "Falkner " + person.Id);
        var browser = await app.BrowserAsync(person);
        return (browser, $"/workbench/{id}", id, await browser.TokenAsync($"/workbench/{id}{Rows}"));
    }
}
