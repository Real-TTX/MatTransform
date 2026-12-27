using System.Net;
using System.Text;
using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Documents;
using MatTransform.Core.Rights;
using MatTransform.Engine.Mapping;
using MatTransform.Infrastructure.Backup;
using MatTransform.Infrastructure.Files;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Pages;

/// <summary>The pages about backups, as the browser sees them.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class BackupPageTests(TestApp app) : IClassFixture<TestApp>
{
    private const string Here = "/settings/backup";

    [DbFact]
    public async Task A_backup_is_made_downloaded_restored_and_deleted()
    {
        var person = await app.ManagerAsync();
        var known = await Known.BeginAsync(app);
        using var browser = await app.BrowserAsync(person);
        Assert.Equal(Here, (await browser.PressAsync(Here, "Jetzt sichern")).Location);
        var page = await browser.GetAsync(Here);
        Assert.Contains("Von Hand", page.Text, StringComparison.Ordinal);
        var name = app.BackupFiles()[0].Name;
        var file = await browser.GetAsync($"{Here}/file/{name}");
        Assert.Equal((name, "application/octet-stream"), (file.File, file.Type));

        await known.ChangeAsync(content => content with { AlwaysAsk = true });
        var look = await browser.GetAsync($"{Here}/restore?name={name}");
        Assert.DoesNotContain("„Nur hier“ bleibt erhalten.", look.Text, StringComparison.Ordinal); // there is nothing it could speak of
        await app.WithDbAsync(async db =>
        {
            var target = await db.Targets.SingleAsync(x => x.Key == known.Target);
            target.Words = new WordList([new WordRow("typed", new WordEntry("Only here", "sku")), .. target.Words.Rows]);
            return await db.SaveChangesAsync();
        });
        look = await browser.GetAsync($"{Here}/restore?name={name}");
        Assert.Contains("„Nur hier“ bleibt erhalten.", look.Text, StringComparison.Ordinal);
        Assert.Equal(["Profiles"], look.Values("Areas")); // only what would change can be chosen
        Assert.Equal(Here, (await browser.SendAsync(look)).Location);
        Assert.Contains("Zurückgespielt: 0 neu, 1 geändert.", (await browser.GetAsync(Here)).Html, StringComparison.Ordinal);
        Assert.Equal(3, await known.VersionAsync());

        var stale = await browser.SendAsync(look); // the page of before, once more
        Assert.Contains("Das wurde gerade an anderer Stelle geändert.", stale.Text, StringComparison.Ordinal);
        Assert.Contains("Hier ist schon alles wie in der Sicherung.", stale.Text, StringComparison.Ordinal);

        page = await browser.GetAsync(Here);
        await browser.PostAsync($"{Here}?handler=Delete", ("name", name), await browser.TokenAsync(Here));
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync($"{Here}/file/{name}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync($"{Here}/restore?name={name}")).Status);
    }

    [DbFact]
    public async Task A_file_from_the_computer_is_looked_at_first()
    {
        var person = await app.ManagerAsync();
        var known = await Known.BeginAsync(app);
        using var browser = await app.BrowserAsync(person);
        var (_, file) = await app.BackupsAsync(backups => backups.ProfileAsync(person, known.Profile));
        var sent = await browser.UploadToAsync(Here, "file", ("Profil.json", file));
        Assert.StartsWith($"{Here}/restore?sent=", sent.Location, StringComparison.Ordinal);
        var look = await browser.GetAsync(sent.Location!);
        Assert.Contains($"Profil „{known.Name}“", look.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Aufbewahren", look.Text, StringComparison.Ordinal); // there are no settings in it

        sent = await browser.UploadToAsync(Here, "file", ("Preise.csv", Lists.Csv()));
        look = await browser.GetAsync(sent.Location!);
        Assert.Contains("Das ist keine Sicherung von MatTransform. Wähle eine andere Datei.", look.Text, StringComparison.Ordinal);
        Assert.Contains("Sicherung wählen", look.Text, StringComparison.Ordinal);
        Assert.Equal(Here, (await browser.UploadToAsync(Here, "file")).Location);

        await app.WithAsync(async sp =>
        {
            var store = sp.GetRequiredService<FileStore>();
            var free = store.Free;
            store.Free = () => Limits.FreeSpace;
            try
            {
                Assert.Equal(Here, (await browser.UploadToAsync(Here, "file", ("Profil.json", file))).Location);
                Assert.Contains("Der Speicher ist voll.", (await browser.GetAsync(Here)).Html, StringComparison.Ordinal);
                store.Free = () => 0;
                Assert.Contains("Es gibt keine neue Sicherung. Der Speicher ist voll.", (await browser.PressAsync(Here, "Jetzt sichern")).Text, StringComparison.Ordinal);
            }
            finally
            {
                store.Free = free;
            }
        });

        Assert.Contains("Die letzte Sicherung ist fehlgeschlagen, heute", (await browser.GetAsync(Here)).Text, StringComparison.Ordinal);
        Assert.Contains("Die letzte Sicherung ist fehlgeschlagen.", (await browser.GetAsync("/")).Text, StringComparison.Ordinal);
        using var editor = await app.BrowserAsync(await app.AddPersonAsync("Edits" + known.Tag, AppRole.Editor));
        Assert.DoesNotContain("Sicherung", (await editor.GetAsync("/")).Text, StringComparison.Ordinal); // who can do nothing about it is not alarmed
        await browser.PressAsync(Here, "Jetzt sichern");
        Assert.DoesNotContain("Sicherung ist fehlgeschlagen", (await browser.GetAsync("/")).Text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task How_many_deliveries_stay_is_chosen_from_a_list()
    {
        using var browser = await app.BrowserAsync(await app.ManagerAsync());
        Assert.Equal(["50"], (await browser.GetAsync(Here)).Values("Keep"));
        await browser.FillAsync(Here, ("Keep", "10"));
        Assert.Equal(["10"], (await browser.GetAsync(Here)).Values("Keep"));
        Assert.Contains("Wähle, wie viele bleiben.", (await browser.FillAsync(Here, ("Keep", "11"))).Text, StringComparison.Ordinal);
        Assert.Contains("Wähle, wie viele bleiben.", (await browser.FillAsync(Here, ("Keep", "all"))).Text, StringComparison.Ordinal);
        Assert.Equal(10, await app.WithDbAsync(db => db.Settings.Select(x => x.KeepDeliveries).SingleAsync()));
    }

    [DbFact]
    public async Task A_profile_as_a_file_is_named_after_its_supplier()
    {
        var known = await Known.BeginAsync(app);
        await app.WithDbAsync(db => db.Profiles.Where(x => x.Id == known.Profile).ExecuteUpdateAsync(set => set.SetProperty(x => x.Name, "Falkner / Söhne")));
        using var browser = await app.BrowserAsync(known.Person);
        var answer = await browser.GetAsync($"/profiles/{known.Profile}/file");
        Assert.Equal(("Profil Falkner _ Söhne.json", "application/octet-stream"), (answer.File, answer.Type));
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("/profiles/999999/file")).Status);
    }

    [Fact]
    public void A_time_that_the_clocks_have_left_out_is_shown_all_the_same() =>
        Assert.Contains("03:30", Web.Pages.Settings.Backup.IndexModel.At(new BackupLine("x", BackupOccasion.Nightly, new DateTime(2027, 3, 28, 2, 30, 0, DateTimeKind.Unspecified), 1)), StringComparison.Ordinal);
}
