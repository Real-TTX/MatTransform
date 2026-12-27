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
        var advice = System.Text.RegularExpressions.Regex.Matches(page.Html, "name=\"advice\" value=\"([^\"]+)\"").Last().Groups[1].Value;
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

    private async Task<(Browser Browser, string Bench, long Id, (string Name, string Value) Token)> BeginAsync()
    {
        var person = await app.AddPersonAsync("Rows" + Guid.NewGuid().ToString("N")[..8], AppRole.Editor);
        var id = await app.BeginAsync(person, "list.csv", List, "Falkner " + person.Id);
        var browser = await app.BrowserAsync(person);
        return (browser, $"/workbench/{id}", id, await browser.TokenAsync($"/workbench/{id}{Rows}"));
    }
}
