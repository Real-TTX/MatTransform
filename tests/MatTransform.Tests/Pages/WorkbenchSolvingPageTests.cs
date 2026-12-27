using System.Text.RegularExpressions;
using MatTransform.Core.Accounts;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Engine.Rules;
using MatTransform.Infrastructure.Workbench;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Pages;

/// <summary>The buttons at what was found, the way a browser sees them: they do what they say, or they say why not, and one click takes them back.</summary>
[Collection(DatabaseCollection.Name)]
public sealed partial class WorkbenchSolvingPageTests(TestApp app) : IClassFixture<TestApp>
{
    private const string Price = "/fields/price", Later = "Danach wurde noch etwas geändert.";

    [DbFact]
    public async Task What_was_left_out_is_said_with_its_number_and_comes_back_with_one_click()
    {
        var (browser, bench, id, token) = await BeginAsync("1;A;;auf Anfrage;;;;\n2;B;;auf Anfrage;;;;\n3;C;;2,00;;;;\n");
        using var _ = browser;
        var page = await browser.GetAsync(bench + Price);
        Assert.Contains("Zeilen weglassen", page.Text, StringComparison.Ordinal);
        var done = await PostAsync(Price, "Advise", 1, ("advice", Advice(page)));
        Assert.Equal(("2 Zeilen weggelassen, auch in künftigen Listen.", "2"), Said(done));
        Assert.Single((await ContentAsync(id)).Profile.RowRules);

        // from another station
        var back = await PostAsync("/rows", "Undo", 2, ("undo", "2"));
        Assert.Equal(("Rückgängig gemacht.", ""), Said(back));
        Assert.Contains("Noch keine Regel", back.Text, StringComparison.Ordinal);
        Assert.Empty((await ContentAsync(id)).Profile.RowRules);

        // of two clicks the second one has nothing left to take back
        Assert.Contains(Later, Said(await PostAsync("/rows", "Undo", 2, ("undo", "2"))).Text, StringComparison.Ordinal);

        Task<Answer> PostAsync(string place, string handler, int revision, (string, string) field) => browser.PostAsync($"{bench}{place}?handler={handler}", token, ("Revision", $"{revision}"), field);
    }

    /// <summary>What was before is only in the memory of the program.</summary>
    [DbFact]
    public async Task After_a_restart_undo_says_that_it_is_too_late()
    {
        var (browser, bench, id, token) = await BeginAsync("1;A;;1,00;;;;\n2;B;;2,00;;;;\n");
        using var _ = browser;
        await browser.PostAsync(bench + "/rows?handler=RulePut", token, ("Revision", "1"), ("Offer", nameof(DropWhen)), ("Of", "name"), ("Comparison", nameof(Comparison.Is)), ("Value", "B"));
        var memory = await app.WithAsync(sp => Task.FromResult(sp.GetRequiredService<ChangeMemory>()));
        var content = await ContentAsync(id);
        for (var other = 0; other < 200; other++)
        {
            memory.Keep(-1 - other, 1, 1, content);
        }

        var late = await browser.PostAsync(bench + "/rows?handler=Undo", token, ("Revision", "2"), ("undo", "2"));
        Assert.Equal(("Das lässt sich nicht mehr zurücknehmen.", ""), Said(late));
        Assert.Single((await ContentAsync(id)).Profile.RowRules);
    }

    [DbFact]
    public async Task A_rule_or_a_step_that_was_removed_comes_back_unless_something_else_was_changed()
    {
        var (browser, bench, id, token) = await BeginAsync("1;A;;1,00;;;;\n2;B;;2,00;;;;\n");
        using var _ = browser;
        var rule = new DropWhen(new Condition("name", Comparison.Is, "B"));
        await browser.PostAsync(bench + "/rows?handler=RulePut", token, ("Revision", "1"), ("Offer", nameof(DropWhen)), ("Of", "name"), ("Comparison", nameof(Comparison.Is)), ("Value", "B"));
        var gone = await browser.PostAsync(bench + "/rows?handler=RuleRemove", token, ("Revision", "2"), ("At", StepKeys.Of([rule])[0]));
        Assert.Equal(("Regel entfernt.", "3"), Said(gone));
        await browser.PostAsync(bench + "/rows?handler=Undo", token, ("Revision", "3"), ("undo", "3"));
        Assert.Equal([rule], (await ContentAsync(id)).Profile.RowRules);

        await browser.PostAsync(bench + "/fields/name?handler=Put", token, ("Revision", "4"), ("Offer", nameof(RemoveText)), ("Kind", nameof(RemoveText)), ("Text", "x"));
        var step = ProfileEdit.StepsOf(await ContentAsync(id), "name")[^1];
        gone = await browser.PostAsync(bench + "/fields/name?handler=Remove", token, ("Revision", "5"), ("At", StepKeys.Of([step])[0]));
        Assert.Equal(("Schritt entfernt.", "6"), Said(gone));
        await browser.PostAsync(bench + "/rows?handler=RuleSwitch", token, ("Revision", "6"), ("At", StepKeys.Of([rule])[0]));
        var refused = await browser.PostAsync(bench + "/rows?handler=Undo", token, ("Revision", "7"), ("undo", "6"));
        Assert.Contains(Later, Said(refused).Text, StringComparison.Ordinal);
        Assert.DoesNotContain(step, ProfileEdit.StepsOf(await ContentAsync(id), "name"));
        Assert.True((await ContentAsync(id)).Profile.RowRules[0].Off);
    }

    /// <summary>Row 350 has no price either, but it is held back for something else, and the button has not named it.</summary>
    [DbFact]
    public async Task A_button_that_would_do_more_than_it_says_does_nothing_and_opens_the_form()
    {
        var (browser, bench, id, token) = await BeginAsync(string.Concat(Enumerable.Range(1, 400).Select(row => $"{row};A;;{(row is > 20 and < 40 or 350 ? "" : "5,00")};;{(row == 350 ? "viele" : "1")};;\n")));
        using var _ = browser;
        var page = await browser.GetAsync(bench + Price);
        Assert.Contains("19 Artikel ohne Preis netto", page.Text, StringComparison.Ordinal);
        var refused = await browser.PostAsync(bench + Price + "?handler=Advise", token, ("Revision", "1"), ("advice", Advice(page)));
        Assert.Contains("Nicht gespeichert: 1 andere Zeile bliebe auch weg.", refused.Text, StringComparison.Ordinal);
        Assert.Contains("data-refused=\"True\"", refused.Html, StringComparison.Ordinal);
        Assert.Empty((await ContentAsync(id)).Profile.ResultRules);
        var open = await browser.PostAsync(bench + Price + "?handler=Advise&open=true", token, ("Revision", "1"), ("advice", Advice(refused)));
        Assert.Contains($"data-bench=\"{bench}/result\"", open.Html, StringComparison.Ordinal);
        Assert.Contains("id=\"step-dialog\"", open.Html, StringComparison.Ordinal);
        Assert.Contains("20 Zeilen fallen weg", open.Text, StringComparison.Ordinal);
    }

    private static string Advice(Answer page) => AdviceButton().Match(page.Html).Groups[1].Value;

    /// <summary>The note, and the state that its button takes back.</summary>
    private static (string Text, string Undo) Said(Answer page)
    {
        var said = Note().Match(page.Html);
        return (System.Net.WebUtility.HtmlDecode(said.Groups[1].Value), said.Groups[2].Value);
    }

    [GeneratedRegex("name=\"advice\" value=\"([^\"]+)\"")]
    private static partial Regex AdviceButton();

    [GeneratedRegex("data-said=\"([^\"]*)\" data-tone=\"[a-z]+\"(?: data-undo=\"([^\"]*)\")?")]
    private static partial Regex Note();

    private Task<ProfileContent> ContentAsync(long id) => app.WithDbAsync(db => db.Drafts.AsNoTracking().Where(x => x.Id == id).Select(x => x.Content).SingleAsync());

    private async Task<(Browser Browser, string Bench, long Id, (string Name, string Value) Token)> BeginAsync(string rows)
    {
        var (person, id) = await app.BeginEveryAsync(rows);
        var browser = await app.BrowserAsync(person);
        return (browser, $"/workbench/{id}", id, await browser.TokenAsync($"/workbench/{id}/rows"));
    }
}
