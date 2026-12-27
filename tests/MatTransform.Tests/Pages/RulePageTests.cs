using System.Net;
using System.Text.RegularExpressions;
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
        var form = await PressAsync(editor, page, "Open", At(page, 0));
        Assert.Equal(["-", " "], [.. Dialog(form, "Text"), .. Dialog(form, "With")]); // a blank stays one
        page = await PressAsync(editor, page, "Put", At(page, 0), ("Offer", nameof(ReplaceText)), ("Kind", nameof(ReplaceText)), ("Text", "-"), ("With", "  +  "));
        Assert.Equal(Json(new ReplaceText("-", "  +  "), new ChangeCase(LetterCase.Upper), new TidySpaces()), page.Values("Document")[0]);
        page = await PressAsync(editor, page, "Switch", At(page, 1));
        Assert.Contains("Nachher a-b a + b", page.Text, StringComparison.Ordinal);
        Assert.Contains("Ausgeschaltet", page.Text, StringComparison.Ordinal);
        page = await PressAsync(editor, page, "Sort", ("Order", Key(page, 2)), ("Order", Key(page, 0)), ("Order", Key(page, 1)));
        Assert.Contains("Nachher a-b a + b", page.Text, StringComparison.Ordinal);
        Assert.StartsWith(Json(new TidySpaces())[..^2], page.Values("Document")[0], StringComparison.Ordinal);
        Assert.Equal(page.Values("Document")[0], (await PressAsync(editor, page, "Sort", ("Order", Key(page, 2)), ("Order", Key(page, 2)), ("Order", Key(page, 0)))).Values("Document")[0]); // no order at all
        page = await PressAsync(editor, page, "Remove", At(page, 1));
        Assert.Equal(Json(new TidySpaces(), new ChangeCase(LetterCase.Upper) { Off = true }), page.Values("Document")[0]);
    }

    /// <summary>A rule belongs to no field, so its kind says nothing about what was typed.</summary>
    [DbFact]
    public async Task A_number_in_a_rule_means_the_same_for_everybody()
    {
        using var editor = await EditorAsync("English");
        await app.WithDbAsync(db => db.Accounts.Where(x => x.Name.StartsWith("English")).ExecuteUpdateAsync(set => set.SetProperty(x => x.Language, "en")));
        var page = await PressAsync(editor, await editor.GetAsync(New), "Put", ("Offer", nameof(WhenEmpty)), ("Kind", nameof(WhenEmpty)), ("Text", "1.125"));
        Assert.Equal(Json(new WhenEmpty("1,125")), page.Values("Document")[0]);
        Assert.Equal(["1.125"], Dialog(await PressAsync(editor, page, "Open", At(page, 0)), "Text"));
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
        Assert.Single(Regex.Matches(refused.Html, "„viel“ ist keine Zahl")); // at the field, and neither below it nor behind the dialog
        Assert.DoesNotContain("Bitte prüfen", refused.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("Der Wert fehlt noch", (await PressAsync(editor, page, "Choose", ("Offer", nameof(PutInFront)))).Text, StringComparison.Ordinal); // nobody has typed yet
        Assert.Equal(Json(), refused.Values("Document")[0]);
    }

    /// <summary>The dialog closes, the buttons are new ones, and the cursor would stand nowhere.</summary>
    [DbFact]
    public async Task The_answer_names_the_step_that_gets_the_cursor()
    {
        using var editor = await EditorAsync("Cursor");
        var page = await PressAsync(editor, await editor.GetAsync(New), "Catalog", ("Document", Json(new TidySpaces(), new ReadNumber(NumberStyle.German))));
        Assert.Contains("data-back=\"step-new\"", page.Html, StringComparison.Ordinal);
        foreach (var (handler, back, fields) in new (string, string, (string, string)[])[]
        {
            ("Choose", "step-1", [("Offer", nameof(DigitsOnly))]), // in front of the number
            ("Choose", "step-new", [("Offer", nameof(CutOff))]),
            ("Put", "step-2", [("Offer", nameof(RoundTo)), ("Kind", nameof(RoundTo)), ("Places", "2")]),
            ("Open", "step-1", [At(page, 1)]),
            ("Remove", "step-0", [At(page, 0)]),
            ("Remove", "step-0", [At(page, 1)]),
        })
        {
            Assert.Contains($"data-back=\"{back}\"", (await PressAsync(editor, page, handler, fields)).Html, StringComparison.Ordinal);
        }

        Assert.Contains("data-back=\"step-new\"", (await PressAsync(editor, page, "Remove", At(page, 0), ("Document", Json(new TidySpaces())))).Html, StringComparison.Ordinal);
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
        Assert.Contains("Das hat gerade jemand anders geändert. Speichern überschreibt es.", told.Text, StringComparison.Ordinal);
        Assert.Equal((Json(new TidySpaces()), "Anders"), (told.Values("Document")[0], told.Values("Description")[0])); // what was typed is still there
        Assert.Contains("gerade jemand anders", (await slow.SendAsync(old, ("Description", "Anders"))).Text, StringComparison.Ordinal);
        Assert.Equal("/rules", (await slow.SendAsync(told)).Location);
        Assert.Equal((Json(new TidySpaces()), "Anders"), await app.WithDbAsync(async db => await db.Rules.Where(x => x.Name == "Zu zweit").SingleAsync() is var saved ? (EngineJson.Write(saved.Content), saved.Description) : default));
        Assert.Equal("/rules", (await slow.SendToAsync(rule + "?handler=Delete", await slow.GetAsync(rule))).Location);
        Assert.Equal(HttpStatusCode.NotFound, (await slow.GetAsync(rule)).Status);
    }

    [DbFact]
    public async Task What_nobody_can_have_typed_is_refused()
    {
        using var editor = await EditorAsync("Refused");
        var page = await editor.GetAsync(New);
        foreach (var document in new[] { "{", "[]", """{"steps":[{"step":"nothing"}]}""", """{"steps":[{"places":2}]}""", """{"steps":[null]}""", """{"steps":[{"step":"calculate","calculation":99,"by":2}]}""" })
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

    /// <summary>The key of the step at a place, see <see cref="StepKeys"/>.</summary>
    private static string Key(Answer page, int place) => StepKeys.Of(EngineJson.Read<RuleContent>(page.Values("Document")[0]).Steps!)[place];

    private static (string Name, string Value) At(Answer page, int place) => ("At", Key(page, place));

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
