using System.Net;
using System.Text;
using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Backup;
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
        Assert.Contains("Hier hat sich gerade etwas geändert. Die Tabelle ist jetzt neu.", stale.Text, StringComparison.Ordinal);
        Assert.Contains("mat-alert--warning", stale.Html, StringComparison.Ordinal); // nobody has made a mistake
        Assert.Contains("Hier ist schon alles wie in der Sicherung.", stale.Text, StringComparison.Ordinal);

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
        sent = await browser.GetAsync(sent.Location!);
        Assert.StartsWith("/profiles/file?sent=", sent.Location, StringComparison.Ordinal); // one profile has a page of its own

        sent = await browser.UploadToAsync(Here, "file", ("Preise.csv", Lists.Csv()));
        var look = await browser.GetAsync(sent.Location!);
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
        Assert.DoesNotContain("Sicherung ist fehlgeschlagen", (await editor.GetAsync("/")).Text, StringComparison.Ordinal); // who can do nothing about it is not alarmed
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

    /// <summary>What goes cannot be brought back, so the page says how much it is before anything is changed.</summary>
    [DbFact]
    public async Task Before_deliveries_go_the_page_asks()
    {
        using var browser = await app.BrowserAsync(await app.ManagerAsync());
        await browser.FillAsync(Here, ("Keep", "50"));
        var known = await Known.BeginAsync(app);
        await app.CopyAsync(known.First, 12);
        var asked = await browser.FillAsync(Here, ("Keep", "10"));
        Assert.Contains("3 Lieferungen löschen?", asked.Text, StringComparison.Ordinal);
        Assert.Equal(50, await KeepAsync());
        Assert.Equal(["10"], asked.Values("Keep"));
        Assert.Equal(["true"], asked.Values("IsSure"));
        Assert.Equal(Here, (await browser.PostAsync($"{Here}?handler=Keep", ("Keep", "10"), ("IsSure", "true"), await browser.TokenAsync(Here))).Location);
        Assert.Equal(10, await KeepAsync());
        Assert.Equal(Here, (await browser.FillAsync(Here, ("Keep", "100"))).Location); // nothing goes, so there is nothing to ask
        await LeaveTenAsync();

        Task<int> KeepAsync() => app.WithDbAsync(db => db.Settings.Select(x => x.KeepDeliveries).SingleAsync());
    }

    /// <summary>The higher number stays, and the table says so.</summary>
    [DbFact]
    public async Task A_restore_never_makes_deliveries_go()
    {
        var person = await app.ManagerAsync();
        var known = await Known.BeginAsync(app);
        await app.CopyAsync(known.First, 12);
        await app.WithDbAsync(db => db.Settings.ExecuteUpdateAsync(set => set.SetProperty(x => x.KeepDeliveries, 10)));
        var file = await app.BytesAsync(await app.BackUpAsync(person));
        await app.WithDbAsync(db => db.Settings.ExecuteUpdateAsync(set => set.SetProperty(x => x.KeepDeliveries, 0)));
        await known.ChangeAsync(content => content with { AlwaysAsk = true });
        using var browser = await app.BrowserAsync(person);
        var look = await browser.GetAsync($"{Here}/restore?sent={await app.SendAsync(person, file)}");
        Assert.Contains("Je Lieferant bleiben alle, nicht 10 wie in der Sicherung.", look.Text, StringComparison.Ordinal);
        Assert.Equal(["Profiles"], look.Values("Areas"));
        await browser.SendAsync(look);
        Assert.Equal(0, await app.WithDbAsync(db => db.Settings.Select(x => x.KeepDeliveries).SingleAsync()));
        await app.CareAsync();
        Assert.Equal(13, await app.WithDbAsync(db => db.Deliveries.CountAsync(x => x.ProfileId == known.Profile)));
        await LeaveTenAsync();
    }

    [DbFact]
    public async Task A_profile_from_a_file_has_a_page_of_its_own()
    {
        var person = await app.ManagerAsync();
        var known = await Known.BeginAsync(app);
        var (_, file) = await app.BackupsAsync(backups => backups.ProfileAsync(person, known.Profile));
        await known.ChangeAsync(content => content with { AlwaysAsk = true });
        await app.WithDbAsync(async db =>
        {
            var target = await db.Targets.SingleAsync(x => x.Key == known.Target);
            target.Fields = new FieldList([.. target.Fields.Rows.Select(row => row with { Field = row.Field with { Required = true } })]);
            return await db.SaveChangesAsync();
        });
        using var browser = await app.BrowserAsync(person);
        Assert.Contains("Profil aus Datei", (await browser.GetAsync("/profiles")).Text, StringComparison.Ordinal);
        Assert.Contains("Profil hier ablegen", (await browser.GetAsync("/profiles/file")).Text, StringComparison.Ordinal);
        var look = await browser.GetAsync((await browser.UploadToAsync("/profiles/file", "file", ("Profil.json", file))).Location!);
        Assert.Contains($"Profil „{known.Name}“ übernehmen?", look.Text, StringComparison.Ordinal);
        Assert.Contains("Nicht angekreuzt ist, was auch andere Profile ändern würde.", look.Text, StringComparison.Ordinal);
        Assert.Contains("name=\"Areas\" value=\"Targets\"", look.Html, StringComparison.Ordinal);
        Assert.Equal(["Profiles"], look.Values("Areas")); // the target can be chosen and is not
        var token = await browser.TokenAsync("/profiles");
        var done = await browser.PostAsync(new Uri(Browser.Home, "/profiles/file").AbsolutePath, ("Sent", look.Values("Sent")[0]), ("Seen", look.Values("Seen")[0]), ("Areas", "Profiles"), token);
        Assert.Equal($"/profiles/{known.Profile}", done.Location);
        Assert.Contains("Übernommen.", (await browser.GetAsync(done.Location!)).Html, StringComparison.Ordinal);
        Assert.All((await app.WithDbAsync(db => db.Targets.AsNoTracking().SingleAsync(x => x.Key == known.Target))).Fields.Rows, row => Assert.True(row.Field.Required));
    }

    /// <summary>Another installation knows this supplier under a key of its own. Afterwards nobody can tell whose list it is.</summary>
    [DbFact]
    public async Task A_supplier_who_would_be_here_twice_is_named()
    {
        var person = await app.ManagerAsync();
        var known = await Known.BeginAsync(app);
        var content = await app.ContentAsync(person);
        var own = content.Profiles.Single(one => one.Name == known.Name);
        var file = Backups.Write(new BackupContent(BackupKind.Profile, content.Created, [content.Targets.Single(one => one.Key == known.Target)], [], [own with { Key = "x" + known.Tag, Name = "Elsewhere " + known.Tag }]));
        using var browser = await app.BrowserAsync(person);
        var look = await browser.GetAsync("/profiles/file?sent=" + await app.SendAsync(person, file));
        Assert.Contains($"Für diese Spalten gibt es hier schon „{known.Name}“. Bei neuen Listen wählst du dann selbst das Profil.", look.Text, StringComparison.Ordinal);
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

    /// <summary>The next test counts too.</summary>
    private async Task LeaveTenAsync()
    {
        await app.WithDbAsync(db => db.Settings.ExecuteUpdateAsync(set => set.SetProperty(x => x.KeepDeliveries, 10)));
        await app.CareAsync();
        await app.WithDbAsync(db => db.Settings.ExecuteUpdateAsync(set => set.SetProperty(x => x.KeepDeliveries, 50)));
    }

    [Fact]
    public void A_time_that_the_clocks_have_left_out_is_shown_all_the_same() =>
        Assert.Contains("03:30", Web.Pages.Settings.Backup.IndexModel.At(new BackupLine("x", BackupOccasion.Nightly, new DateTime(2027, 3, 28, 2, 30, 0, DateTimeKind.Unspecified), 1)), StringComparison.Ordinal);
}
