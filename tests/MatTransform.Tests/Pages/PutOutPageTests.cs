using System.Globalization;
using System.Net;
using System.Text;
using MatTransform.Core.Accounts;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Rights;
using MatTransform.Engine.Writing;
using MatTransform.Tests.Services.Targets;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Tests.Pages;

/// <summary>Saving, putting out and downloading the way a browser sees it.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class PutOutPageTests(SampleApp app) : IClassFixture<SampleApp>
{
    [DbFact]
    public async Task From_the_last_station_to_the_files()
    {
        var (person, target) = await BeginAsync();
        var draft = await app.BeginAsync(person, target, "Falkner " + person.Id);
        await app.OutputAsync(person, draft);
        using var browser = await app.BrowserAsync(person);
        var station = await browser.GetAsync($"/workbench/{draft}/output");
        Assert.Contains("5 Artikel bereit, 1 Zeile bleibt draußen", station.Text, StringComparison.Ordinal);
        Assert.Contains("Speichern und 5 ausgeben", station.Text, StringComparison.Ordinal);

        var saved = await SaveAsync(browser, station, putOut: true);
        await app.WorkAsync("files");
        var page = await browser.GetAsync(saved);
        Assert.Contains("Gespeichert als Fassung 1.", page.Html, StringComparison.Ordinal);
        Assert.Contains("Profil, Fassung 1", page.Text, StringComparison.Ordinal);
        var delivery = Number(saved);
        var files = (await app.ResultAsync(person, delivery)).Files;
        Assert.Equal(3, files.Count);
        foreach (var file in files)
        {
            var answer = await browser.GetAsync($"{saved}/files/{file.Id}");
            Assert.Equal((HttpStatusCode.OK, file.FileName, "application/octet-stream"), (answer.Status, answer.File, answer.Type));
            Assert.Contains($"{saved}/files/{file.Id}", page.Html, StringComparison.Ordinal);
        }

        var result = await browser.GetAsync(saved + "/result");
        Assert.Contains("5 Artikel.", result.Text, StringComparison.Ordinal);
        Assert.Contains("010003", result.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("10004", result.Text, StringComparison.Ordinal); // it has an error
        Assert.Equal(saved, (await browser.GetAsync($"/workbench/{draft}/output")).Location); // the way back leads to where it has gone
        Assert.Contains("Das Profil ist schon gespeichert, als Fassung 1.", (await browser.GetAsync(saved)).Html, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task A_file_belongs_to_its_delivery()
    {
        var (person, target) = await BeginAsync();
        var one = (await app.PutOutAsync(person, target, "Falkner " + person.Id)).Delivery!.Value;
        var other = (await app.PutOutAsync(person, target, "Pellin " + person.Id)).Delivery!.Value;
        var file = (await app.ResultAsync(person, one)).Files[0].Id;
        using var browser = await app.BrowserAsync(person);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync($"/deliveries/{other}/files/{file}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync($"/deliveries/{one}/files/999999")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("/deliveries/999999/result")).Status);
    }

    [DbFact]
    public async Task What_blocks_is_said_and_there_is_no_button_to_put_it_out()
    {
        var (person, target) = await BeginAsync();
        var saved = await app.PutOutAsync(person, target, "Falkner " + person.Id);
        var delivery = await app.CalculateAsync(person, saved.Profile, "ohne-preis.csv", PutOut.List.Replace(";price;", ";EK;", StringComparison.Ordinal));
        using var browser = await app.BrowserAsync(person);
        var page = await browser.GetAsync($"/deliveries/{delivery}");
        Assert.Contains("Die Spalte „price“ fehlt in der Datei.", page.Text, StringComparison.Ordinal);
        Assert.Contains(" EK ", page.Text, StringComparison.Ordinal); // what is there instead
        Assert.DoesNotContain("handler=PutOut", page.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("Keine Hinweise", page.Text, StringComparison.Ordinal);
        Assert.Contains("ohne-preis.csv: kann so nicht ausgegeben werden", (await browser.GetAsync("/")).Text, StringComparison.Ordinal);
        var run = (await app.ResultAsync(person, delivery)).Run!;
        var forced = await browser.PostAsync($"/deliveries/{delivery}?handler=PutOut", await browser.TokenAsync($"/deliveries/{delivery}"), ("Run", Text(run.Id)), ("Outputs", run.Input.Outputs[0].Key));
        Assert.Equal((HttpStatusCode.OK, DeliveryState.Check), (forced.Status, (await app.DeliveryAsync(delivery)).State));

        var checker = await app.AddPersonAsync("Checker" + person.Id, AppRole.Checker);
        using var other = await app.BrowserAsync(checker);
        Assert.DoesNotContain("In der Werkbank öffnen", (await other.GetAsync($"/deliveries/{delivery}")).Text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task The_files_are_chosen_on_the_delivery()
    {
        var (person, target) = await BeginAsync();
        var delivery = await app.CalculateAsync(person, (await app.PutOutAsync(person, target, "Falkner " + person.Id)).Profile, "neu.csv");
        var run = (await app.ResultAsync(person, delivery)).Run!;
        var here = $"/deliveries/{delivery}";
        using var browser = await app.BrowserAsync(person);
        Assert.Contains("5 Artikel ausgeben", (await browser.GetAsync(here)).Text, StringComparison.Ordinal);
        var token = await browser.TokenAsync(here);
        var none = await browser.PostAsync(here + "?handler=PutOut", token, ("Run", Text(run.Id)));
        Assert.Contains("Wähle mindestens eine Ausgabe.", none.Text, StringComparison.Ordinal);
        foreach (var (number, key) in new[] { (Text(run.Id), "unknown"), ("999999", run.Input.Outputs[0].Key), ("x", run.Input.Outputs[0].Key) })
        {
            var refused = await browser.PostAsync(here + "?handler=PutOut", token, ("Run", number), ("Outputs", key));
            Assert.Equal((HttpStatusCode.OK, DeliveryState.Check), (refused.Status, (await app.DeliveryAsync(delivery)).State));
        }

        var second = run.Input.Outputs[1].Key;
        Assert.Equal(here, (await browser.PostAsync(here + "?handler=PutOut", token, ("Run", Text(run.Id)), ("Outputs", second))).Location);
        Assert.Contains("Wird gerechnet", (await browser.GetAsync(here)).Text, StringComparison.Ordinal);
        await app.WorkAsync("files");
        Assert.Equal([second, null], (await app.ResultAsync(person, delivery)).Files.Select(file => file.OutputKey));
        Assert.Contains("Noch einmal ausgeben", (await browser.GetAsync(here)).Text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task Somebody_else_has_saved_and_the_page_asks_what_to_do()
    {
        var (person, target) = await BeginAsync();
        var delivery = (await app.PutOutAsync(person, target, "Tannhof " + person.Id)).Delivery!.Value;
        var other = await app.AddPersonAsync("Berta" + person.Id, AppRole.Editor);
        var (mine, theirs) = (await app.ReopenAsync(person, delivery), await app.ReopenAsync(other, delivery));
        using var browser = await app.BrowserAsync(person);
        var here = $"/workbench/{mine}/fields/name";
        var open = await browser.GetAsync(here);
        Assert.Contains("Als Fassung 2 speichern", open.Text, StringComparison.Ordinal);
        await app.SaveAsync(other, theirs, putOut: false);
        await app.WorkAsync("files");

        var told = await browser.SendAsync(open);
        Assert.Equal(HttpStatusCode.OK, told.Status);
        Assert.Contains($"{other.Name} hat Fassung 2 gespeichert.", told.Text, StringComparison.Ordinal);
        Assert.Contains(person.Name, told.Text, StringComparison.Ordinal); // the own change is still there
        var over = await browser.SendToAsync(here + "?handler=Save", told);
        Assert.Equal($"/deliveries/{delivery}", over.Location);
        Assert.Contains("Gespeichert als Fassung 3.", (await browser.GetAsync(over.Location!)).Html, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task The_profile_that_fits_is_chosen_already()
    {
        var (person, target) = await BeginAsync();
        var profile = (await app.PutOutAsync(person, target, "Lindvogel " + person.Id)).Profile;
        var next = await app.ReadAsync(person, "lindvogel.csv", Encoding.UTF8.GetBytes(PutOut.List));
        using var browser = await app.BrowserAsync(person);
        var here = $"/import/{next.Id}";
        var page = await browser.GetAsync(here);
        Assert.Equal([Text(profile)], page.Values("Profile"));
        Assert.Contains("8 von 8 Spalten passen.", page.Text, StringComparison.Ordinal);
        foreach (var wrong in new[] { "", "999999" })
        {
            Assert.Contains("Wähle ein Profil.", (await browser.FillAsync(here, ("Profile", wrong))).Text, StringComparison.Ordinal);
        }

        Assert.Equal($"/deliveries/{next.Id}", (await browser.FillAsync(here, ("Profile", Text(profile)))).Location);
        Assert.Equal($"/deliveries/{next.Id}", (await browser.GetAsync(here)).Location); // an old tab goes on where the delivery is
        await app.WorkAsync("files");
        Assert.Contains("5 Artikel ausgeben", (await browser.GetAsync($"/deliveries/{next.Id}")).Text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task Without_an_output_there_is_a_way_to_make_one()
    {
        var person = await app.AddPersonAsync("Leer" + Guid.NewGuid().ToString("N")[..8], AppRole.Editor);
        var target = await app.TargetAsync();
        var draft = await app.BeginAsync(person, target, "Pellin " + person.Id);
        await app.OutputAsync(person, draft);
        using var browser = await app.BrowserAsync(person);
        var here = $"/workbench/{draft}/output";
        var station = await browser.GetAsync(here);
        Assert.Contains("Ausgabe anlegen", station.Text, StringComparison.Ordinal);
        Assert.Contains("Das Profil hat keine Ausgabe.", station.Text, StringComparison.Ordinal);
        Assert.Matches("id=\"next\"[^>]*disabled", station.Html);
        Assert.Contains("Wähle mindestens eine Ausgabe.", (await browser.SendAsync(station, ("putOut", "true"))).Text, StringComparison.Ordinal);
        var saved = await SaveAsync(browser, station, putOut: false);
        await app.WorkAsync("files");
        Assert.Contains("Das Profil hat keine Ausgabe.", (await browser.GetAsync(saved)).Text, StringComparison.Ordinal);
    }

    /// <summary>Between looking and putting out somebody has deleted one of the files that were to be made.</summary>
    [DbFact]
    public async Task An_output_that_is_gone_is_told_and_what_is_left_can_go_out()
    {
        var (person, target) = await BeginAsync();
        var delivery = await app.CalculateAsync(person, (await app.PutOutAsync(person, target, "Falkner " + person.Id)).Profile, "neu.csv");
        var run = (await app.ResultAsync(person, delivery)).Run!;
        using var browser = await app.BrowserAsync(person);
        var here = $"/deliveries/{delivery}";
        var open = await browser.GetAsync(here);
        await app.WithDbAsync(db => db.Outputs.Where(x => x.Key == run.Input.Outputs[1].Key).ExecuteDeleteAsync());
        Assert.Equal(here, (await browser.SendAsync(open)).Location);
        await app.WorkAsync("files");
        var page = await browser.GetAsync(here);
        Assert.Contains("Seitdem hat sich etwas geändert. Das ist das neue Ergebnis.", page.Text, StringComparison.Ordinal);
        Assert.Equal([run.Input.Outputs[0].Key], page.Values("Outputs"));
        Assert.Equal(here, (await browser.SendAsync(page)).Location);
        await app.WorkAsync("files");
        Assert.Equal(DeliveryState.Done, (await app.DeliveryAsync(delivery)).State);
    }

    private static async Task<string> SaveAsync(Browser browser, Answer station, bool putOut) =>
        (await browser.SendAsync(station, ("putOut", putOut ? "true" : "false"))).Location ?? throw new InvalidOperationException("It was not saved.");

    private async Task<(Person Person, string Target)> BeginAsync() =>
        (await app.AddPersonAsync("Page" + Guid.NewGuid().ToString("N")[..8], AppRole.Editor), await app.TargetAsync(new CsvFormat(), new JsonFormat()));

    private static long Number(string address) => long.Parse(address[(address.LastIndexOf('/') + 1)..], CultureInfo.InvariantCulture);

    private static string Text(long number) => number.ToString(CultureInfo.InvariantCulture);
}
