using System.Net;
using System.Text;
using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Files;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Pages;

/// <summary>Files arrive in the browser, and are looked at there.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class DeliveryPageTests(TestApp app) : IClassFixture<TestApp>
{
    [DbFact]
    public async Task One_file_opens_its_delivery_which_shows_what_was_found()
    {
        using var browser = await CheckerAsync("One");
        var here = (await browser.UploadAsync("/import", ("Falkner <Mai>.xlsx", Lists.Xlsx()))).Location!;
        Assert.StartsWith("/deliveries/", here, StringComparison.Ordinal);
        var reading = await browser.GetAsync(here);
        Assert.Contains("Datei wird gelesen …", reading.Text, StringComparison.Ordinal);
        Assert.Contains("data-again=\"Reading\"", reading.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("Löschen", reading.Text, StringComparison.Ordinal);

        await app.WorkAsync("files");
        var read = await browser.GetAsync(here);
        Assert.DoesNotContain("data-again", read.Html, StringComparison.Ordinal);
        Assert.Contains("Falkner <Mai>.xlsx Profil wählen", read.Text, StringComparison.Ordinal);
        Assert.Contains("Excel, 3 Zeilen, 6 Spalten", read.Text, StringComparison.Ordinal);
        Assert.Contains("Artikel-Nr. 3 FK-10001 FK-10002 FK-10003", read.Text, StringComparison.Ordinal);
        Assert.Contains("3 Zeilen gelesen", read.Text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task Several_files_lead_to_the_list()
    {
        using var browser = await CheckerAsync("Several");
        var here = (await browser.UploadAsync("/", ("Pellin.xml", Lists.Xml()), ("Lindvogel.json", Lists.Json()))).Location!;
        Assert.StartsWith("/deliveries?new=", here, StringComparison.Ordinal);
        var list = await browser.GetAsync(here);
        Assert.Contains("2 Dateien importiert.", list.Text, StringComparison.Ordinal);
        Assert.Contains("Wird gelesen", list.Text, StringComparison.Ordinal);
        Assert.Contains("data-again", list.Html, StringComparison.Ordinal);
        await app.WorkAsync("files");
        Assert.DoesNotContain("data-again", (await browser.GetAsync(here)).Html, StringComparison.Ordinal);
        Assert.DoesNotContain("importiert.", (await browser.GetAsync("/deliveries")).Text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task A_file_that_is_refused_is_named_and_the_others_arrive()
    {
        using var browser = await CheckerAsync("Refused");
        var answer = await browser.UploadAsync("/import", [.. Enumerable.Range(1, Limits.Uploads + 1).Select(i => ($"Tannhof {i}.csv", Lists.Csv()))]);
        Assert.Contains("Tannhof 11.csv Höchstens 10 Dateien auf einmal.", answer.Text, StringComparison.Ordinal);
        Assert.Contains("10 andere Dateien sind angekommen.", answer.Text, StringComparison.Ordinal);
        Assert.Contains("Wähle eine Datei.", (await browser.UploadAsync("/import")).Text, StringComparison.Ordinal);
    }

    /// <summary>The web server writes a large form there before anything of ours runs.</summary>
    [DbFact]
    public async Task The_folder_for_half_files_is_there_before_a_form_is_read()
    {
        using var browser = await CheckerAsync("Emptied");
        var folder = Path.Combine(app.DataFolder, "tmp");
        Directory.Delete(folder, recursive: true);
        Assert.Equal(HttpStatusCode.OK, (await browser.UploadAsync("/import")).Status); // without a file
        Assert.True(Directory.Exists(folder));
    }

    [DbFact]
    public async Task Nothing_is_read_from_the_browser_when_the_disk_is_full()
    {
        using var browser = await CheckerAsync("Full");
        var store = await app.WithAsync(sp => Task.FromResult(sp.GetRequiredService<FileStore>()));
        var free = store.Free;
        store.Free = () => Limits.FreeSpace;
        try
        {
            Assert.Equal("/import", (await browser.UploadAsync("/import", ("Voll.csv", Lists.Csv()))).Location);
        }
        finally
        {
            store.Free = free;
        }

        Assert.Contains("data-toast=\"Der Speicher ist voll. Lösche alte Lieferungen.\"", (await browser.GetAsync("/import")).Html, StringComparison.Ordinal);
        Assert.False(await app.WithDbAsync(db => db.Deliveries.AnyAsync(x => x.FileName == "Voll.csv")));
    }

    [DbFact]
    public async Task Nobody_sends_more_than_a_person_can_in_a_minute()
    {
        var person = await app.AddPersonAsync("Flood", AppRole.Checker);
        using var browser = await app.BrowserAsync(person);
        for (var i = 0; i < Limits.UploadsAMinute; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await browser.UploadAsync("/import")).Status);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await browser.UploadAsync("/import")).Status);
        using var other = await CheckerAsync("Dry");
        Assert.Equal(HttpStatusCode.OK, (await other.UploadAsync("/import")).Status); // it counts for the person and not for the address
    }

    [DbFact]
    public async Task What_cannot_be_read_says_what_to_do_and_the_file_comes_back_as_it_was()
    {
        using var browser = await CheckerAsync("Pdf");
        var file = Encoding.UTF8.GetBytes("<!DOCTYPE html><html><body><script>alert(1)</script></body></html>");
        var here = (await browser.UploadAsync("/import", ("Prüfliste „Mai“.html", file))).Location!.Replace("?go=1", "", StringComparison.Ordinal);
        await app.WorkAsync("files");
        var page = await browser.GetAsync(here);
        Assert.Contains("Das ist eine Webseite und keine Liste Lade die Datei beim Lieferanten neu herunter.", page.Text, StringComparison.Ordinal);
        Assert.Contains("Andere Datei wählen Original Löschen", page.Text, StringComparison.Ordinal);

        var original = await browser.GetAsync(here + "/original");
        Assert.Equal(Encoding.UTF8.GetString(file), original.Html);
        Assert.Equal("application/octet-stream", original.Type);
        Assert.Equal("nosniff", string.Join(',', original.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("Prüfliste „Mai“.html", original.File);
    }

    [DbFact]
    public async Task A_failed_one_is_read_again_and_nobody_else_can_do_it_twice()
    {
        var person = await app.AddPersonAsync("Again", AppRole.Checker);
        using var browser = await app.BrowserAsync(person);
        var here = "/deliveries/" + await app.FailAsync(person, "Falkner.csv");
        var failed = await browser.GetAsync(here);
        Assert.Contains("Das Lesen ist fehlgeschlagen.", failed.Text, StringComparison.Ordinal);
        Assert.Equal(here, (await browser.SendToAsync(here + "?handler=Retry", failed)).Location);
        Assert.Contains("gerade an anderer Stelle geändert", (await browser.SendToAsync(here + "?handler=Retry", failed)).Text, StringComparison.Ordinal);
        var refused = await browser.SendToAsync(here + "?handler=Delete", failed);
        Assert.Contains("Die Datei wird gerade gelesen.", refused.Text, StringComparison.Ordinal);
        Assert.Contains($"data-again=\"Reading\" data-again-url=\"{here}\"", refused.Html, StringComparison.Ordinal); // where the form went to nothing can be read
        Assert.Contains($"content=\"3;url={here}\"", refused.Html, StringComparison.Ordinal);
        await app.WorkAsync("files");
        Assert.Contains("Profil wählen", (await browser.GetAsync(here)).Text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task A_deleted_one_is_gone_with_its_file()
    {
        var person = await app.AddPersonAsync("Delete", AppRole.Checker);
        using var browser = await app.BrowserAsync(person);
        var first = await app.ReadAsync(person, "Zweimal.csv", Lists.Csv(7));
        var second = await app.ReadAsync(person, "Zweimal anders.csv", Lists.Csv(7));
        var here = $"/deliveries/{second.Id}";
        var page = await browser.GetAsync(here);
        Assert.Contains("Diese Datei kam schon heute, ", page.Text, StringComparison.Ordinal);
        Assert.Contains($"href=\"/deliveries/{first.Id}\"", page.Html, StringComparison.Ordinal);
        Assert.Contains("data-confirm-title=\"„Zweimal anders.csv“ löschen?\"", page.Html, StringComparison.Ordinal);
        Assert.Equal("/deliveries", (await browser.SendToAsync(here + "?handler=Delete", page)).Location);
        Assert.Contains("data-toast=\"Lieferung gelöscht.\"", (await browser.GetAsync("/deliveries")).Html, StringComparison.Ordinal);
        foreach (var gone in new[] { here, here + "/original", "/deliveries/999999", "/deliveries/999999/original", "/deliveries/abc" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync(gone)).Status);
        }
    }

    [DbFact]
    public async Task Who_may_only_look_gets_no_buttons_and_can_change_nothing()
    {
        var sender = await app.AddPersonAsync("Sender", AppRole.Checker);
        var here = "/deliveries/" + await app.FailAsync(sender, "Tannhof.csv");
        using var viewer = await app.BrowserAsync(await app.AddPersonAsync("Looker"));
        var start = await viewer.GetAsync("/");
        Assert.DoesNotContain("href=\"/import\"", start.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("mat-nav__badge", start.Html, StringComparison.Ordinal);
        Assert.Contains("Noch offen", start.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Wartet auf dich", start.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("type=\"file\"", (await viewer.GetAsync("/")).Html, StringComparison.Ordinal);
        var page = await viewer.GetAsync(here);
        Assert.Contains("Original", page.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Löschen", page.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Erneut versuchen", page.Text, StringComparison.Ordinal);
        foreach (var handler in new[] { "Retry", "Delete" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await viewer.SendToAsync($"{here}?handler={handler}", page)).Status);
        }

        Assert.Equal(DeliveryState.Failed, (await app.DeliveryAsync(long.Parse(here.Split('/')[^1], null))).State);
    }

    [DbFact]
    public async Task Many_columns_are_shown_when_somebody_asks_for_them()
    {
        var person = await app.AddPersonAsync("Wide", AppRole.Checker);
        using var browser = await app.BrowserAsync(person);
        var delivery = await app.ReadAsync(person, "Breit.csv", Table(Limits.Columns + 2));
        var here = $"/deliveries/{delivery.Id}";
        var some = await browser.GetAsync(here);
        Assert.Contains("Alle 1.000 Spalten zeigen", some.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Merkmal 16 ", some.Text, StringComparison.Ordinal);
        var all = (await browser.GetAsync(here + "?all=true")).Text;
        Assert.Contains("Merkmal 1000 ", all, StringComparison.Ordinal);
        Assert.DoesNotContain("Merkmal 1001 ", all, StringComparison.Ordinal);
        Assert.Contains("Das sind die ersten 1.000 Spalten.", all, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task A_column_without_a_name_gets_one_in_the_language_of_the_person()
    {
        var person = await app.AddPersonAsync("Unnamed", AppRole.Checker);
        using var browser = await app.BrowserAsync(person);
        var bare = await app.ReadAsync(person, "Nackt.csv", Encoding.UTF8.GetBytes("4006381333931;12,50\n4006381333948;13,50\n4006381333955;14,50\n"));
        Assert.Contains("Spalte 1 3 4006381333931", (await browser.GetAsync($"/deliveries/{bare.Id}")).Text, StringComparison.Ordinal);
        var gap = await app.ReadAsync(person, "Lücke.csv", Encoding.UTF8.GetBytes("Artikel;;Preis\nA1;blau;1,50\nA2;rot;2,50\n"));
        Assert.Contains("Unbenannte Spalte 1 2 blau rot", (await browser.GetAsync($"/deliveries/{gap.Id}")).Text, StringComparison.Ordinal);
    }

    private static byte[] Table(int columns)
    {
        var places = Enumerable.Range(1, columns).ToList();
        return Encoding.UTF8.GetBytes(string.Join(';', places.Select(i => $"Merkmal {i}")) + "\n" + string.Join(';', places.Select(i => $"Wert {i}")) + "\n" + string.Join(';', places.Select(i => $"Wort {i}")) + "\n");
    }

    private async Task<Browser> CheckerAsync(string name) => await app.BrowserAsync(await app.AddPersonAsync(name, AppRole.Checker));
}
