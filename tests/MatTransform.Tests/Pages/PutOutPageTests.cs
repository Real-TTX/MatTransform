using System.Globalization;
using System.Net;
using System.Text;
using MatTransform.Core.Accounts;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Rights;
using MatTransform.Engine.Rules;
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
        Assert.Contains("5 Artikel bereit 6 Zeilen: 1 mit Fehler", station.Text, StringComparison.Ordinal);
        Assert.Contains("Speichern und 5 ausgeben", station.Text, StringComparison.Ordinal);

        var saved = await SaveAsync(browser, station, putOut: true);
        await app.WorkAsync("files");
        var page = await browser.GetAsync(saved);
        Assert.Contains("Profil gespeichert (Fassung 1).", page.Html, StringComparison.Ordinal);
        Assert.Contains("5 Artikel ausgegeben", page.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("mat-btn--primary", page.Html, StringComparison.Ordinal); // nothing is left to do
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
        var delivery = await app.CalculateAsync(person, saved.Profile, "ohne-preis.csv", "sku;name;gtin;price;weight;pack;since;active\nF-1;Hammer;;auf Anfrage;;;;\n");
        using var browser = await app.BrowserAsync(person);
        var page = await browser.GetAsync($"/deliveries/{delivery}");
        Assert.Contains("So kann nichts ausgegeben werden", page.Text, StringComparison.Ordinal);
        Assert.Contains("auf Anfrage", page.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("handler=PutOut", page.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("Keine Hinweise", page.Text, StringComparison.Ordinal);
        Assert.Contains("Keine Zeile ist fehlerfrei.", (await browser.GetAsync("/")).Text, StringComparison.Ordinal);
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
        Assert.Contains("Wähle eine Ausgabe.", none.Text, StringComparison.Ordinal);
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
        var done = await browser.GetAsync(here);
        Assert.Contains("Noch einmal ausgeben", done.Text, StringComparison.Ordinal);
        Assert.Equal([second], done.Values("Outputs").Intersect([second])); // both can be chosen, and the one that is there is ticked
        Assert.Equal(here, (await browser.PostAsync(here + "?handler=PutOut", token, ("Run", Text(run.Id)), ("Outputs", second))).Location); // the second click, late
        Assert.DoesNotContain("mat-alert--danger", (await browser.GetAsync(here)).Html, StringComparison.Ordinal);
        Assert.Equal(DeliveryState.Done, (await app.DeliveryAsync(delivery)).State);
        await app.WithDbAsync(db => db.Files.Where(x => x.OutputKey == second).ExecuteUpdateAsync(set => set.SetProperty(x => x.WrittenAt, x => x.WrittenAt.AddDays(-3))));
        Assert.Contains("Steht noch von ", (await browser.GetAsync(here)).Text, StringComparison.Ordinal);
    }

    /// <summary>What an outsider sees who opens a list that has gone out, after the columns of the profile have changed.</summary>
    [DbFact]
    public async Task A_finished_list_that_cannot_go_out_again_keeps_its_files_and_says_why()
    {
        var (person, target) = await BeginAsync();
        var saved = await app.PutOutAsync(person, target, "Falkner " + person.Id);
        var delivery = saved.Delivery!.Value;
        var here = $"/deliveries/{delivery}";
        using var browser = await app.BrowserAsync(person);
        var open = await browser.GetAsync(here);
        await app.WithDbAsync(async db => // the next version takes the price from another column
        {
            var version = await db.Versions.SingleAsync(x => x.ProfileId == saved.Profile);
            var next = new MatTransform.Core.Profiles.ProfileVersion { ProfileId = saved.Profile, Number = 2, Title = version.Title, AuthorName = "x", CreateDate = DateTime.UtcNow, Content = MatTransform.Core.Profiles.ProfileEdit.SetColumn(version.Content, "price", "EK", []) };
            db.Versions.Add(next);
            await db.SaveChangesAsync();
            return await db.Profiles.Where(x => x.Id == saved.Profile).ExecuteUpdateAsync(set => set.SetProperty(x => x.CurrentVersionId, next.Id));
        });
        Assert.Equal(here, (await browser.SubmitAsync(here + "?handler=PutOut", open)).Location);
        await app.WorkAsync("files");
        var page = await browser.GetAsync(here);
        Assert.Contains("Noch einmal ausgeben geht so nicht", page.Text, StringComparison.Ordinal);
        Assert.Contains("Das Profil hat jetzt Fassung 2.", page.Text, StringComparison.Ordinal);
        Assert.Contains("Preis netto: Die Spalte „EK“ fehlt in der Datei.", page.Text, StringComparison.Ordinal);
        Assert.Contains("5 Artikel ausgegeben", page.Text, StringComparison.Ordinal);
        Assert.Contains("value=\"fields/price\"", page.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("handler=PutOut", page.Html, StringComparison.Ordinal);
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
        Assert.Contains($"Tannhof {person.Id}.csv", open.Text, StringComparison.Ordinal);
        await app.SaveAsync(other, theirs, putOut: false);
        await app.WorkAsync("files");

        var told = await browser.SendAsync(open);
        Assert.Equal(HttpStatusCode.OK, told.Status);
        Assert.Contains($"{other.Name} hat inzwischen Fassung 2 gespeichert", told.Text, StringComparison.Ordinal);
        Assert.Contains("Deine Änderungen sind noch nicht gespeichert.", told.Text, StringComparison.Ordinal);
        Assert.Contains("Meine speichern (Fassung 3)", told.Text, StringComparison.Ordinal);
        Assert.Contains("Fassung 2 übernehmen", told.Text, StringComparison.Ordinal);
        Assert.Contains(person.Name, told.Text, StringComparison.Ordinal); // the own change is still there
        var over = await browser.SendToAsync(here + "?handler=Save", told);
        Assert.Equal($"/deliveries/{delivery}", over.Location);
        Assert.Contains("Profil gespeichert (Fassung 3).", (await browser.GetAsync(over.Location!)).Html, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task The_profile_that_fits_is_chosen_already()
    {
        var (person, target) = await BeginAsync();
        var profile = (await app.PutOutAsync(person, target, "Lindvogel " + person.Id)).Profile;
        var next = await app.ReadAsync(person, "lindvogel.csv", "sku;name;gtin;price;weight;pack;since;active;a;b;c;d;e;f;g;h;i\nF-1;Hammer;;12,50;1;1;31.01.2027;ja;1;2;3;4;5;6;7;8;9\n"u8.ToArray()); // most of it is unknown, so nobody can be sure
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
        Assert.Contains("1 Artikel ausgeben", (await browser.GetAsync($"/deliveries/{next.Id}")).Text, StringComparison.Ordinal);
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
        Assert.Contains($"/outputs/new?draft={draft}", station.Html, StringComparison.Ordinal);
        Assert.Contains("Wähle eine Ausgabe.", (await browser.SendAsync(station, ("putOut", "true"))).Text, StringComparison.Ordinal);
        var saved = await SaveAsync(browser, station, putOut: false);
        await app.WorkAsync("files");
        Assert.Contains("Das Profil hat keine Ausgabe.", (await browser.GetAsync(saved)).Text, StringComparison.Ordinal);
    }

    /// <summary>Whoever makes an output because the profile needs one goes on where they were.</summary>
    [DbFact]
    public async Task A_new_output_leads_back_to_the_workbench_and_is_ticked_there()
    {
        var person = await app.AddPersonAsync("Neu" + Guid.NewGuid().ToString("N")[..8], AppRole.Editor);
        var target = await app.TargetAsync();
        var draft = await app.BeginAsync(person, target, "Pellin " + person.Id);
        await app.OutputAsync(person, draft);
        using var browser = await app.BrowserAsync(person);
        var here = $"/workbench/{draft}/output";
        var id = await app.WithDbAsync(db => db.Targets.Where(x => x.Key == target).Select(x => x.Id).SingleAsync());
        var form = $"/targets/{id}/outputs/new?draft={draft}";
        Assert.Contains($"href=\"{here}\"", (await browser.GetAsync(form)).Html, StringComparison.Ordinal);
        Assert.Equal(here, (await browser.FillAsync(form, ("Name", "Webshop"), ("Fields", "sku"))).Location);
        var part = (await app.OutputAsync(person, draft)).Output!;
        Assert.Equal(("Webshop", true), (part.Outputs[0].Name, part.Outputs[0].IsChosen));

        var revision = (await app.OutputAsync(person, draft)).Draft.Revision;
        await app.BenchAsync(service => service.SetOutputsAsync(person, draft, revision, []));
        await app.OutputAsync(person, draft);
        var none = await browser.GetAsync(here);
        Assert.Contains("Wähle eine Ausgabe.", none.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Das Profil hat keine Ausgabe.", none.Text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task The_rows_that_stay_out_are_seen_before_anything_goes_out()
    {
        var (person, target) = await BeginAsync();
        var delivery = await app.CalculateAsync(person, (await app.PutOutAsync(person, target, "Falkner " + person.Id)).Profile, "neu.csv");
        var here = $"/deliveries/{delivery}";
        using var browser = await app.BrowserAsync(person);
        Assert.Contains($"href=\"{here}/rows\"", (await browser.GetAsync(here)).Html, StringComparison.Ordinal);
        var rows = await browser.GetAsync(here + "/rows");
        Assert.Contains("6 Zeilen: 1 mit Fehler", rows.Text, StringComparison.Ordinal);
        Assert.Contains("5 Preis netto: „auf Anfrage“ ist keine Zahl Beheben 10004 =Zange auf Anfrage 0,5 1 ja", rows.Text, StringComparison.Ordinal);
        var file = (await app.ResultAsync(person, delivery)).Rest!;
        Assert.Equal((HttpStatusCode.OK, file.FileName), ((await browser.GetAsync($"{here}/files/{file.Id}")).Status, (await browser.GetAsync($"{here}/files/{file.Id}")).File));
        Assert.Matches("^/workbench/[0-9]+/fields/price\\?row=5$", (await browser.PostAsync(here + "?handler=Open", await browser.TokenAsync(here), ("Place", "fields/price?row=5"))).Location);
        Assert.Matches("^/workbench/[0-9]+/fields$", (await browser.PostAsync(here + "?handler=Open", await browser.TokenAsync(here), ("Place", "//example.com"))).Location);

        using var viewer = await app.BrowserAsync(await app.AddPersonAsync("Looks" + person.Id));
        var seen = await viewer.GetAsync(here + "/rows");
        Assert.Contains("„auf Anfrage“ ist keine Zahl", seen.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Beheben", seen.Text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task What_the_rules_leave_out_is_looked_at_beside_the_errors()
    {
        var (person, target) = await BeginAsync();
        var draft = await app.BeginAsync(person, target, "Pellin " + person.Id);
        await app.ChangeAsync(person, draft, content => content with { Profile = content.Profile with { RowRules = [new DropWhen(new Condition("sku", Comparison.Is, "10001"))] } });
        var delivery = (await app.SaveAsync(person, draft)).Delivery!.Value;
        await app.WorkAsync("files");
        using var browser = await app.BrowserAsync(person);
        var here = $"/deliveries/{delivery}";
        Assert.Contains("6 Zeilen: 1 durch eine Regel weggelassen, 1 mit Fehler", (await browser.GetAsync(here)).Text, StringComparison.Ordinal);
        var wrong = await browser.GetAsync(here + "/rows");
        Assert.Contains("ist keine Zahl", wrong.Text, StringComparison.Ordinal);
        Assert.Contains($"href=\"{here}/rows?left=true\"", wrong.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("Zeile weglassen, wenn", wrong.Text, StringComparison.Ordinal);
        var left = await browser.GetAsync(here + "/rows?left=true");
        Assert.Contains("Zeile weglassen, wenn sku „10001“ ist", left.Text, StringComparison.Ordinal);
        Assert.Contains("value=\"rows?row=2\"", left.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("ist keine Zahl", left.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"all\"", left.Html, StringComparison.Ordinal); // that file holds the errors

        using var viewer = await app.BrowserAsync(await app.AddPersonAsync("Views" + person.Id));
        Assert.DoesNotContain("Regel öffnen", (await viewer.GetAsync(here + "/rows?left=true")).Text, StringComparison.Ordinal);
    }

    /// <summary>No row has an error, and still nothing can go out. Every page has to say why.</summary>
    [DbTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task When_rules_leave_out_everything_every_page_says_so(bool inResult)
    {
        var (person, target) = await BeginAsync();
        var draft = await app.BeginAsync(person, target, "Tannhof " + person.Id);
        await app.ChangeAsync(person, draft, content => content with
        {
            Profile = inResult ? content.Profile with { ResultRules = [new KeepWhen(new Condition("name", Comparison.Is, "nichts"))] } : content.Profile with { RowRules = [new DropWhen(new Condition("name", Comparison.IsNotEmpty))] },
        });
        const string Why = "Deine Regeln lassen alle Zeilen weg.";
        var output = await app.OutputAsync(person, draft);
        Assert.Equal(CheckCode.NoRowLeft, output.Output!.Block!.Code);
        using var browser = await app.BrowserAsync(person);
        var station = await browser.GetAsync($"/workbench/{draft}/output");
        Assert.Contains(Why, station.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Keine Hinweise", station.Text, StringComparison.Ordinal);
        Assert.Contains($"tf-station  is-bad\" id=\"station-{(inResult ? 3 : 1)}\"", station.Html, StringComparison.Ordinal);

        var delivery = (await app.SaveAsync(person, draft, putOut: false)).Delivery!.Value;
        await app.WorkAsync("files");
        var page = await browser.GetAsync($"/deliveries/{delivery}");
        Assert.Contains(Why, page.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Keine Hinweise", page.Text, StringComparison.Ordinal);
        Assert.Contains($"name=\"Place\" value=\"{(inResult ? "result" : "rows")}\"", page.Html, StringComparison.Ordinal);
    }

    /// <summary>There are changes from another list in the workbench, and nobody should take them for this one.</summary>
    [DbFact]
    public async Task Changes_from_another_list_are_asked_about()
    {
        var (person, target) = await BeginAsync();
        var saved = await app.PutOutAsync(person, target, "Falkner " + person.Id);
        var other = await app.CalculateAsync(person, saved.Profile, "neu.csv");
        var draft = await app.ReopenAsync(person, saved.Delivery!.Value);
        using var browser = await app.BrowserAsync(person);
        var here = $"/deliveries/{other}";
        var token = await browser.TokenAsync(here);
        var asked = await browser.PostAsync(here + "?handler=Open", token, ("Place", "reading"));
        Assert.Contains($"Du hast noch Änderungen aus „Falkner {person.Id}.csv“.", asked.Text, StringComparison.Ordinal);
        Assert.Equal(["reading"], asked.Values("Place").Take(1));
        Assert.Equal($"/workbench/{draft}/reading", (await browser.PostAsync(here + "?handler=Open", token, ("Place", "reading"), ("Keep", "false"))).Location);
        Assert.Equal(0, (await app.OutputAsync(person, draft)).Draft.Saved!.Changes);
        Assert.Contains("neu.csv", (await browser.GetAsync($"/workbench/{draft}/reading")).Text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task Whoever_may_only_deliver_chooses_the_profile_and_can_choose_another_one()
    {
        var (person, target) = await BeginAsync();
        var profile = (await app.PutOutAsync(person, target, "Pellin Licht " + person.Id)).Profile;
        var right = (await app.PutOutAsync(person, target, "Pellin Farben " + person.Id)).Profile;
        await app.ForgetAsync(); // otherwise the file is recognised
        using var browser = await app.BrowserAsync(await app.AddPersonAsync("Checks" + person.Id, AppRole.Checker));
        var sent = (await browser.UploadAsync("/import", ("Pellin Licht.csv", Encoding.UTF8.GetBytes(PutOut.List)))).Location!;
        await app.WorkAsync("files");
        var choose = (await browser.GetAsync(sent)).Location!;
        Assert.StartsWith("/import/", choose, StringComparison.Ordinal);
        var here = choose.Replace("/import/", "/deliveries/", StringComparison.Ordinal);
        Assert.Contains($"href=\"{choose}\"", (await browser.GetAsync(here)).Html, StringComparison.Ordinal);
        await browser.FillAsync(choose, ("Profile", Text(profile)));
        await app.WorkAsync("files");
        var page = await browser.GetAsync(here);
        Assert.Contains("Anderes Profil wählen", page.Text, StringComparison.Ordinal);
        Assert.Contains($"href=\"{choose}\"", page.Html, StringComparison.Ordinal);
        Assert.Contains("Pellin Farben", (await browser.GetAsync(choose)).Text, StringComparison.Ordinal);
        Assert.Equal((DeliveryState.Check, profile), (await app.DeliveryAsync(Number(here)) is var before ? before.State : default, before.ProfileId)); // looking changes nothing
        await browser.FillAsync(choose, ("Profile", Text(right)));
        await app.WorkAsync("files");
        Assert.Equal(right, (await app.DeliveryAsync(Number(here))).ProfileId);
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
        Assert.Equal(here, (await browser.SubmitAsync(here + "?handler=PutOut", open)).Location);
        await app.WorkAsync("files");
        var page = await browser.GetAsync(here);
        Assert.Contains("Seitdem hat sich etwas geändert. Das ist das neue Ergebnis.", page.Text, StringComparison.Ordinal);
        Assert.Equal([run.Input.Outputs[0].Key], page.Values("Outputs"));
        Assert.Equal(here, (await browser.SubmitAsync(here + "?handler=PutOut", page)).Location);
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
