using System.Globalization;
using MatTransform.Core.Accounts;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Core.Rules;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Writing;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Tests.Pages;

/// <summary>A saved rule for whole rows on its page.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class RowRulePageTests(TestApp app) : IClassFixture<TestApp>
{
    private const string New = "/rules/new";

    [DbFact]
    public async Task A_rule_for_rows_is_made_and_tried_with_a_delivery()
    {
        var (person, _, delivery) = await BeginAsync();
        using var browser = await app.BrowserAsync(person);
        var token = await browser.TokenAsync(New);
        var page = await browser.PostAsync(New + "?handler=Probe", token, ("Stage", "Rows"));
        Assert.Contains("name=\"Drawn\"", page.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("name=\"TestValues\"", page.Html, StringComparison.Ordinal);
        (string, string)[] typed = [token, ("Name", "Ohne Preis " + person.Id), ("Stage", "Rows"), ("Kind", nameof(DropWhen)), ("Drawn", $"Rows {nameof(DropWhen)} "), ("Of", "price"), ("Comparison", nameof(Comparison.IsEmpty)), ("Delivery", Text(delivery))];
        page = await browser.PostAsync(New + "?handler=Probe", typed);
        Assert.Contains("1 Zeile fällt weg", page.Text, StringComparison.Ordinal);
        Assert.Equal("/rules", (await browser.PostAsync(New + "?handler=Save", typed)).Location);
        var rule = await app.WithDbAsync(db => db.Rules.AsNoTracking().SingleAsync(x => x.Name == "Ohne Preis " + person.Id));
        Assert.Equal((RuleStage.Rows, new DropWhen(new Condition("price", Comparison.IsEmpty))), (rule.Stage, rule.Content.Row));

        page = await browser.GetAsync("/rules/" + rule.Id);
        Assert.Contains("price", page.Values("Of"));
        Assert.Contains("Ohne Preis " + person.Id, (await browser.GetAsync("/rules")).Text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task Another_kind_or_another_target_begins_the_form_anew()
    {
        var (person, target, _) = await BeginAsync();
        using var browser = await app.BrowserAsync(person);
        var token = await browser.TokenAsync(New);
        (string, string)[] typed = [token, ("Name", "Hoch " + person.Id), ("Stage", "Result"), ("TargetId", Text(target)), ("Of", "sku"), ("Value", "7"), ("Comparison", nameof(Comparison.Is))];
        var page = await browser.PostAsync(New + "?handler=Probe", [.. typed, ("Kind", nameof(DropWhen)), ("Drawn", $"Result {nameof(DropWhen)} {target}")]);
        Assert.Equal(["7"], page.Values("Value"));
        page = await browser.PostAsync(New + "?handler=Probe", [.. typed, ("Kind", nameof(ReportWhen)), ("Drawn", $"Result {nameof(DropWhen)} {target}")]);
        Assert.Equal([""], page.Values("Value"));
        Assert.Equal([$"Result {nameof(ReportWhen)} {target}"], page.Values("Drawn"));

        // without a target there is nothing to choose from
        var refused = await browser.PostAsync(New + "?handler=Save", token, ("Name", "Hoch " + person.Id), ("Stage", "Result"), ("Kind", nameof(DropRepeated)), ("Of", "sku"));
        Assert.Null(refused.Location);
        Assert.Contains("Hoch " + person.Id, refused.Values("Name"));
    }

    [DbFact]
    public async Task A_rule_in_use_says_who_uses_it_and_how_many_get_the_change()
    {
        var (person, target, delivery) = await BeginAsync();
        var rule = await app.WithDbAsync(async db =>
        {
            var added = db.Rules.Add(new SavedRule { Name = "Einmal " + person.Id, NameKey = "EINMAL " + person.Id, Stage = RuleStage.Result, TargetId = target, Content = new RuleContent(null, new DropRepeated("sku", Occurrence.Last)) }).Entity;
            await db.SaveChangesAsync();
            return added;
        });
        var draft = (await app.OpenAsync(person, delivery)).Id;
        await app.ChangeAsync(person, draft, content => RuleEdit.Add(content, RuleStage.Result, new SavedRowRule(rule.Key), out _));
        using var browser = await app.BrowserAsync(person);
        var page = await browser.GetAsync("/rules/" + rule.Id);
        Assert.Contains("Falkner " + person.Id, page.Text, StringComparison.Ordinal);
        Assert.Contains("1 Zeile fällt weg", page.Text, StringComparison.Ordinal);
        Assert.Equal("/rules", (await browser.SendAsync(page)).Location);
        Assert.Contains("1 Profil rechnet", (await browser.GetAsync("/rules")).Html, StringComparison.Ordinal);
        page = await browser.PostAsync($"/rules/{rule.Id}?handler=Delete", await browser.TokenAsync("/rules/" + rule.Id));
        Assert.Contains("Falkner " + person.Id, page.Text, StringComparison.Ordinal);
        Assert.True(await app.WithDbAsync(db => db.Rules.AnyAsync(x => x.Id == rule.Id)));
    }

    private static string Text(long number) => number.ToString(CultureInfo.InvariantCulture);

    private async Task<(Person Person, long Target, long Delivery)> BeginAsync()
    {
        var person = await app.AddPersonAsync("Rows" + Guid.NewGuid().ToString("N")[..8], AppRole.Editor);
        var key = await app.TargetAsync(new CsvFormat());
        var saved = await app.PutOutAsync(person, key, "Falkner " + person.Id, "sku;name;gtin;price;weight;pack;since;active\n1;Hammer;;1,00;;;;\n1;Hammer;;2,00;;;;\n2;Zange;;;;;;\n");
        return (person, await app.WithDbAsync(db => db.Targets.Where(x => x.Key == key).Select(x => x.Id).SingleAsync()), saved.Delivery!.Value);
    }
}
