using System.Text;
using MatTransform.Core.Accounts;
using MatTransform.Core.Bench;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Engine.Rules;
using MatTransform.Tests.Services.Targets;
using MatTransform.Tests.Support;
using MatTransform.Web.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Tests.Pages;

/// <summary>What stands beside a field, and where its buttons lead.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class WorkbenchFieldPageTests(SampleApp app) : IClassFixture<SampleApp>
{
    private const string Euro = "T-1;Hammer;1,50 €\nT-2;Zange;3,20 €\n";

    [DbFact]
    public async Task The_currency_of_all_prices_is_filled_in_with_one_click()
    {
        var (browser, bench, id) = await BeginAsync(Euro);
        using var _ = browser;
        var page = await browser.GetAsync(bench + "currency");
        Assert.Contains("id=\"currency\"", page.Html, StringComparison.Ordinal);
        Assert.Contains("Immer „EUR“", page.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"currency\"", (await browser.GetAsync(bench + "category")).Html, StringComparison.Ordinal);

        await browser.PostAsync(bench + "currency?handler=Currency", await browser.TokenAsync(bench + "currency"), ("Revision", page.Values("Revision")[0]));
        Assert.Equal([new FixedValue("EUR")], ProfileEdit.StepsOf(await app.WithDbAsync(db => db.Drafts.Where(x => x.Id == id).Select(x => x.Content).SingleAsync()), "currency"));
        Assert.DoesNotContain("id=\"currency\"", (await browser.GetAsync(bench + "currency")).Html, StringComparison.Ordinal);
    }

    [DbTheory]
    [InlineData("T-1;Hammer;1,50 €\nT-2;Zange;3,20 $\n")]
    [InlineData("T-1;Hammer;1,50\nT-2;Zange;3,20\n")]
    [InlineData("T-1;Hammer;1,50 kr\nT-2;Zange;3,20 kr\n")] // of which country?
    public async Task Nobody_is_offered_a_currency_that_the_file_does_not_say(string rows)
    {
        var (browser, bench, _) = await BeginAsync(rows);
        using var _1 = browser;
        Assert.DoesNotContain("id=\"currency\"", (await browser.GetAsync(bench + "currency")).Html, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task A_currency_that_has_a_column_needs_no_offer()
    {
        var (browser, bench, _) = await BeginAsync(Euro);
        using var _1 = browser;
        await browser.PostAsync(bench + "currency?handler=Column", await browser.TokenAsync(bench + "currency"), ("Revision", (await browser.GetAsync(bench + "currency")).Values("Revision")[0]), ("Source", "Bezeichnung"));
        var page = (await browser.GetAsync(bench + "currency")).Html;
        Assert.Contains("id=\"fixed\"", page, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"currency\"", page, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task The_window_of_a_fixed_value_says_for_which_field_and_gives_the_cursor_back()
    {
        var (browser, bench, _) = await BeginAsync(Euro);
        using var _1 = browser;
        var page = await browser.GetAsync(bench + "category");
        Assert.Contains("handler=Choose&By=fixed", page.Html, StringComparison.Ordinal);
        var token = await browser.TokenAsync(bench + "category");
        var revision = ("Revision", page.Values("Revision")[0]);
        var asked = await browser.PostAsync(bench + "category?handler=Choose&By=fixed", token, revision, ("Offer", nameof(FixedValue)));
        Assert.Contains("Fester Wert für „Warengruppe“", asked.Text, StringComparison.Ordinal);
        Assert.Contains("data-back=\"fixed\"", asked.Html, StringComparison.Ordinal);
        Assert.Equal(["fixed"], asked.Values("By")); // also when something typed is wrong
        Assert.Contains("data-back=\"step-new\"", (await browser.PostAsync(bench + "category?handler=Choose", token, revision, ("Offer", nameof(FixedValue)))).Html, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task Each_step_has_a_button_to_change_it_and_numbers_stand_at_the_right()
    {
        var (browser, bench, _) = await BeginAsync(Euro);
        using var _1 = browser;
        var html = (await browser.GetAsync(bench + "price_net")).Html;
        Assert.Contains("id=\"edit-", html, StringComparison.Ordinal);
        Assert.Contains("tf-right", html, StringComparison.Ordinal);
        Assert.DoesNotContain("tf-right", (await browser.GetAsync(bench + "name")).Html, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task The_chip_of_the_texts_counts_every_text()
    {
        var rows = string.Concat(Enumerable.Range(1, 400).Select(i => $"T-{i};{Name(i)};1,50 €\n"));
        var person = await app.AddPersonAsync("Chips", AppRole.Editor);
        var draft = await BeginDraftAsync(person, rows);
        var view = await app.CountedAsync(person, draft, new BenchPlace(BenchStation.Fields, "name"));
        Assert.Equal(400, Assert.Single(view.Field!.Chips, chip => chip.Kind == SpellingKind.Text).Rows);

        // endless patterns with a digit, and a few names without one
        static string Name(int i) => i % 4 == 0 ? "Hammer" + new string('x', i / 4) : string.Concat(Enumerable.Range(0, 8).Select(bit => (i >> bit & 1) == 0 ? "a " : "7-"));
    }

    [Theory]
    [InlineData("Falkner.csv", "Falkner.csv")]
    [InlineData("Falkner_2027-01_final.csv", "<span class=\"tf-file-name\" title=\"Falkner_2027-01_final.csv\"><span>Falkner_2027-</span><span>01_final.csv</span></span>")]
    [InlineData("Preise & Rabatte für den Handel 2027", "<span class=\"tf-file-name\" title=\"Preise &amp; Rabatte f&#252;r den Handel 2027\"><span>Preise &amp; Rabatte f&#252;r den Han</span><span>del 2027</span></span>")]
    public void A_long_file_name_keeps_its_end(string name, string expected) => Assert.Equal(expected, FileLook.Of(name).ToString());

    private async Task<(Browser Browser, string Bench, long Id)> BeginAsync(string rows)
    {
        var person = await app.AddPersonAsync("Field" + Guid.NewGuid().ToString("N")[..8], AppRole.Editor);
        var draft = await BeginDraftAsync(person, rows);
        await app.CountedAsync(person, draft, new BenchPlace(BenchStation.Fields, "price_net")); // the numbers are there
        return (await app.BrowserAsync(person), $"/workbench/{draft}/fields/", draft);
    }

    private Task<long> BeginDraftAsync(Person person, string rows) => app.BeginAsync(person, "Tannhof.csv", Encoding.UTF8.GetBytes("Artikel-Nr.;Bezeichnung;Netto-EK\n" + rows), "Tannhof " + person.Id);
}
