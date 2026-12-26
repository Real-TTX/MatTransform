using System.Net;
using MatTransform.Core.Documents;
using MatTransform.Core.Rights;
using MatTransform.Core.Rules;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;
using MatTransform.Tests.Support;
using MatTransform.Web.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Tests.Pages;

/// <summary>Puts rules together the way the page does it: button by button, with everything typed so far.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class RulePageTests(TestApp app) : IClassFixture<TestApp>
{
    private const string New = "/rules/new";

    [DbFact]
    public async Task A_rule_grows_step_by_step_and_shows_what_it_makes_of_each_value()
    {
        using var editor = await EditorAsync("Grows");
        var page = await PressAsync(editor, await editor.GetAsync(New), "Probe", ("Name", "Preise lesen"), ("TestValues", "1.249,00 €\n\n  2,49 €\nauf Anfrage"));
        Assert.Contains("Nachher 1.249,00 € 1.249,00 € leer leer ·· 2,49 € ·· 2,49 € auf Anfrage auf Anfrage", page.Text, StringComparison.Ordinal);
        page = await PressAsync(editor, page, "Choose", ("Offer", "ReadNumber.German"));
        page = await PressAsync(editor, page, "Put", ("Offer", nameof(RemoveText)), ("Kind", nameof(RemoveText)), ("Text", "€"));
        Assert.Matches("€“ entfernen.*Zahl lesen, deutsch", page.Text); // put in front of the step that needs a clean text
        Assert.Contains("Nachher 1.249,00 € 1.249 leer leer ·· 2,49 € 2,49 auf Anfrage „auf Anfrage“ ist keine Zahl", page.Text, StringComparison.Ordinal);

        Assert.Equal("/rules", (await editor.SendAsync(page)).Location);
        var list = await editor.GetAsync("/rules");
        Assert.Contains("Preise lesen Feld · 2 Schritte", list.Text, StringComparison.Ordinal);
        var stored = await app.WithDbAsync(db => db.Rules.SingleAsync(x => x.Name == "Preise lesen"));
        Assert.Equal("1.249,00 €\n\n  2,49 €\nauf Anfrage", stored.TestValues!.ReplaceLineEndings("\n"));
        Assert.Equal([new RemoveText("€"), new ReadNumber(NumberStyle.German)], stored.Content.Steps);
    }

    [DbFact]
    public async Task Steps_are_changed_switched_off_sorted_and_removed()
    {
        using var editor = await EditorAsync("Changes");
        var page = await PressAsync(editor, await editor.GetAsync(New), "Probe", ("TestValues", "a-b"), ("Document", Json(new ReplaceText("-", " "), new ChangeCase(LetterCase.Upper), new TidySpaces())));
        var form = await PressAsync(editor, page, "Open", ("At", "0"));
        Assert.Equal(["-", " "], [.. Dialog(form, "Text"), .. Dialog(form, "With")]); // a blank stays one
        page = await PressAsync(editor, page, "Put", ("At", "0"), ("Offer", nameof(ReplaceText)), ("Kind", nameof(ReplaceText)), ("Text", "-"), ("With", "  +  "));
        Assert.Equal(Json(new ReplaceText("-", "  +  "), new ChangeCase(LetterCase.Upper), new TidySpaces()), page.Values("Document")[0]);
        page = await PressAsync(editor, page, "Switch", ("At", "1"));
        Assert.Contains("Nachher a-b a + b", page.Text, StringComparison.Ordinal);
        Assert.Contains("Ausgeschaltet", page.Text, StringComparison.Ordinal);
        page = await PressAsync(editor, page, "Sort", ("Order", "2"), ("Order", "0"), ("Order", "1"));
        Assert.Contains("Nachher a-b a + b", page.Text, StringComparison.Ordinal);
        Assert.StartsWith(Json(new TidySpaces())[..^2], page.Values("Document")[0], StringComparison.Ordinal);
        Assert.Equal(page.Values("Document")[0], (await PressAsync(editor, page, "Sort", ("Order", "2"), ("Order", "2"), ("Order", "0"))).Values("Document")[0]); // no order at all
        page = await PressAsync(editor, page, "Remove", ("At", "1"));
        Assert.Equal(Json(new TidySpaces(), new ChangeCase(LetterCase.Upper) { Off = true }), page.Values("Document")[0]);
    }

    [DbFact]
    public async Task Each_step_can_be_chosen_and_has_a_picture()
    {
        using var editor = await EditorAsync("Chooses");
        var start = await PressAsync(editor, await editor.GetAsync(New), "Probe", ("TestValues", "12"));
        var catalog = await PressAsync(editor, start, "Catalog");
        foreach (var offer in StepCatalog.For(RuleStage.Field))
        {
            Assert.Contains($"value=\"{offer.Key}\"", catalog.Html, StringComparison.Ordinal);
            var answer = await PressAsync(editor, start, "Choose", ("Offer", offer.Key));
            Assert.Equal(offer.Ready, !answer.Html.Contains("id=\"step-dialog\"", StringComparison.Ordinal));
            Assert.Contains($"#mat-i-{StepLook.IconOf(offer.Step)}\"", answer.Html, StringComparison.Ordinal);
            Assert.Contains(offer.Name("de"), catalog.Text, StringComparison.Ordinal);
        }

        var shared = await PressAsync(editor, start, "Catalog", ("Stage", "Shared"));
        Assert.DoesNotContain("value=\"RoundTo\"", shared.Html, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task A_step_shows_what_it_would_do_and_what_is_missing()
    {
        using var editor = await EditorAsync("Tries");
        var page = await PressAsync(editor, await editor.GetAsync(New), "Probe", ("TestValues", "FALKNER\nPellin"));
        var tried = await PressAsync(editor, page, "Try", ("Offer", nameof(Translate)), ("Kind", nameof(Translate)), ("From", "FALKNER"), ("From", ""), ("To", "Falkner"), ("To", ""));
        Assert.Contains("Nachher FALKNER Falkner Pellin Pellin", tried.Text[tried.Text.IndexOf("Vorschau", StringComparison.Ordinal)..], StringComparison.Ordinal);
        var refused = await PressAsync(editor, page, "Put", ("Offer", nameof(Calculate)), ("Kind", nameof(Calculate)), ("By", "viel"));
        Assert.Contains("id=\"step-dialog\"", refused.Html, StringComparison.Ordinal);
        Assert.Equal(["viel"], Dialog(refused, "By"));
        Assert.Equal(Json(), refused.Values("Document")[0]);
    }

    [DbFact]
    public async Task Of_two_people_with_the_same_rule_the_second_one_is_told()
    {
        using var quick = await EditorAsync("Quick");
        using var slow = await EditorAsync("Slow");
        await quick.FillAsync(New, ("Name", "Zu zweit"), ("Document", Json(new TidySpaces())));
        var rule = "/rules/" + await app.WithDbAsync(db => db.Rules.Where(x => x.Name == "Zu zweit").Select(x => x.Id).SingleAsync());
        var old = await slow.GetAsync(rule);
        await quick.FillAsync(rule, ("Document", Json(new DigitsOnly())));
        var told = await slow.SendAsync(old, ("Description", "Anders"));
        Assert.Contains("gerade an anderer Stelle geändert", told.Text, StringComparison.Ordinal);
        Assert.Equal((Json(new DigitsOnly()), ""), (told.Values("Document")[0], told.Values("Description")[0]));
        Assert.Equal("/rules", (await slow.SendToAsync(rule + "?handler=Delete", told)).Location);
        Assert.Equal(HttpStatusCode.NotFound, (await slow.GetAsync(rule)).Status);
    }

    [DbFact]
    public async Task What_nobody_can_have_typed_is_refused()
    {
        using var editor = await EditorAsync("Refused");
        var page = await editor.GetAsync(New);
        foreach (var document in new[] { "{", "[]", """{"steps":[{"step":"nothing"}]}""", """{"steps":[{"places":2}]}""", """{"steps":[null]}""" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await editor.SendToAsync(New + "?handler=Probe", page, ("Document", document))).Status);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await editor.SendToAsync(New + "?handler=Choose", page, ("Offer", "Nothing"))).Status);
        foreach (var handler in new[] { "Open", "Put", "Try" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await editor.SendToAsync($"{New}?handler={handler}", page, ("At", "3"), ("Offer", "RemoveText"), ("Kind", "RemoveText"), ("Text", "x"))).Status);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await editor.GetAsync("/rules/nothing")).Status);
        Assert.Contains("Schritt", (await editor.SendAsync(page, ("Name", "Leer"))).Text, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await editor.SendToAsync(New + "?handler=Probe", page, ("Document", """{"steps":[]}"""))).Status);
    }

    private static string Json(params Step[] steps) => EngineJson.Write(new RuleContent(steps));

    /// <summary>What a field of the open step holds.</summary>
    private static IReadOnlyList<string> Dialog(Answer page, string name) => (page with { Html = page.Html[page.Html.IndexOf("id=\"step-dialog\"", StringComparison.Ordinal)..] }).Values(name);

    private static async Task<Answer> PressAsync(Browser browser, Answer page, string handler, params (string Name, string Value)[] fields)
    {
        var answer = await browser.SendToAsync($"{New}?handler={handler}", page, fields);
        Assert.True(answer.Status == HttpStatusCode.OK, $"{handler}: {answer.Status}");
        return answer;
    }

    private async Task<Browser> EditorAsync(string name) => await app.BrowserAsync(await app.AddPersonAsync(name, AppRole.Editor));
}
