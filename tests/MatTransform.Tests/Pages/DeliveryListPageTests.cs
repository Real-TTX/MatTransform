using MatTransform.Core;
using MatTransform.Core.Rights;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Tests.Pages;

/// <summary>The start page and the list, from an empty installation to a full one.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class DeliveryListPageTests(TestApp app) : IClassFixture<TestApp>
{
    [DbFact]
    public async Task The_start_page_invites_at_first_and_then_shows_what_waits()
    {
        var person = await app.AddPersonAsync("Start", AppRole.Checker);
        using var browser = await app.BrowserAsync(person);
        using var viewer = await app.BrowserAsync(await app.AddPersonAsync("Zuschauer"));

        var empty = await browser.GetAsync("/");
        Assert.Contains("Preisliste hier ablegen", empty.Text, StringComparison.Ordinal);
        Assert.Contains("MatTransform macht daraus deine Felder.", empty.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Wartet auf dich", empty.Text, StringComparison.Ordinal);
        Assert.Contains("Noch keine Preislisten", (await viewer.GetAsync("/")).Text, StringComparison.Ordinal);
        Assert.Contains("Noch keine Lieferung Importiere deine erste Preisliste.", (await browser.GetAsync("/deliveries")).Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Importiere", (await viewer.GetAsync("/deliveries")).Text, StringComparison.Ordinal);

        await app.ReadAsync(person, "Pellin.pdf", "%PDF-1.4"u8.ToArray());
        var clear = await browser.GetAsync("/");
        Assert.Contains("Nichts mehr offen.", clear.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("noch offen", clear.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("macht daraus", clear.Text, StringComparison.Ordinal); // whoever has begun knows it

        for (var i = 1; i <= Limits.WaitingShown + 1; i++)
        {
            await app.ReadAsync(person, $"Falkner {i}.csv", Lists.Csv(i));
        }

        await app.FailAsync(person, "Tannhof.csv");
        var full = await browser.GetAsync("/");
        Assert.Contains("Start 12 noch offen", full.Text, StringComparison.Ordinal);
        Assert.Contains("Noch offen 12", full.Text, StringComparison.Ordinal); // a new profile is not made by a checker
        using var editor = await app.BrowserAsync(await app.AddPersonAsync("Maker", AppRole.Editor));
        Assert.Contains("Wartet auf dich 12", (await editor.GetAsync("/")).Text, StringComparison.Ordinal);
        Assert.Contains("Tannhof.csv Das Lesen ist fehlgeschlagen.", full.Text, StringComparison.Ordinal);
        Assert.Contains("Falkner 11.csv 11 Zeilen, 6 Spalten", full.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Falkner 2.csv", full.Text, StringComparison.Ordinal);
        Assert.Contains("Alle 12 zeigen", full.Text, StringComparison.Ordinal);

        await ListAsync(browser);
    }

    private async Task ListAsync(Browser browser)
    {
        Assert.Contains("13 Lieferungen", (await browser.GetAsync("/deliveries")).Text, StringComparison.Ordinal);
        var open = (await browser.GetAsync("/deliveries?show=Open")).Text;
        Assert.Contains("12 Lieferungen", open, StringComparison.Ordinal);
        Assert.DoesNotContain("Pellin.pdf", open, StringComparison.Ordinal);
        Assert.Contains("1 Lieferung ", (await browser.GetAsync("/deliveries?show=Unreadable")).Text, StringComparison.Ordinal);

        var search = await browser.GetAsync("/deliveries?q=tann");
        Assert.Contains("href=\"/deliveries?show=Unreadable&amp;q=tann\"", search.Html, StringComparison.Ordinal); // another tab keeps the search
        var found = search.Text;
        Assert.Contains("Tannhof.csv", found, StringComparison.Ordinal);
        Assert.DoesNotContain("Falkner", found, StringComparison.Ordinal);
        Assert.Contains("Nichts gefunden", (await browser.GetAsync("/deliveries?q=100%25")).Text, StringComparison.Ordinal);
        Assert.Contains("Nichts gefunden", (await browser.GetAsync("/deliveries?show=Unreadable&q=tann")).Text, StringComparison.Ordinal);
        Assert.Contains("13 Lieferungen", (await browser.GetAsync("/deliveries?show=nonsense&page=99")).Text, StringComparison.Ordinal);

        await app.WithDbAsync(db => db.Deliveries.Where(x => x.FileName == "Pellin.pdf").ExecuteDeleteAsync());
        Assert.Contains("Hier ist nichts", (await browser.GetAsync("/deliveries?show=Unreadable")).Text, StringComparison.Ordinal);

        await app.WithDbAsync(db => db.Database.ExecuteSqlAsync($"""insert into "Delivery" overriding system value select (jsonb_populate_record(d, jsonb_build_object('Id', 1000 + n, 'FileName', 'Lindvogel ' || n || '.csv'))).* from "Delivery" d, generate_series(1, 50) n where d."FileName" = 'Falkner 1.csv'"""));
        Assert.Contains("Lindvogel 50.csv", (await browser.GetAsync("/deliveries")).Text, StringComparison.Ordinal);
        var second = await browser.GetAsync("/deliveries?page=2");
        Assert.Contains("Falkner 1.csv", second.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Lindvogel", second.Text, StringComparison.Ordinal);
    }
}
