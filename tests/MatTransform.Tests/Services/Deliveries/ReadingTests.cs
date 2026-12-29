using System.IO.Compression;
using System.Text;
using MatTransform.Core.Accounts;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Jobs;
using MatTransform.Core.Log;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Infrastructure.Files;
using MatTransform.Infrastructure.Housekeeping;
using MatTransform.Infrastructure.Jobs;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace MatTransform.Tests.Services.Deliveries;

/// <summary>Files that are no lists, and what happens when the program does not survive one.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class ReadingTests(TestApp app) : IClassFixture<TestApp>
{
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(2) + TimeSpan.FromSeconds(1);

    [DbTheory]
    [InlineData(FileTrouble.Pdf, "%PDF-1.7 ...", "Preise.pdf")]
    [InlineData(FileTrouble.Pdf, "%PDF-1.7 ...", "Preise.xlsx")]
    [InlineData(FileTrouble.NoList, "\u0001\0\0\0", "Bild.png")]
    [InlineData(FileTrouble.Empty, "", "Leer.csv")]
    [InlineData(FileTrouble.Empty, " \r\n\r\n ", "Leer.txt")]
    [InlineData(FileTrouble.WebPage, "<!DOCTYPE html><html><body>Bitte anmelden</body></html>", "Preise.csv")]
    [InlineData(FileTrouble.OldExcelXml, "<?xml version=\"1.0\"?><Workbook xmlns=\"urn:schemas-microsoft-com:office:spreadsheet\"/>", "Preise.xls")]
    [InlineData(FileTrouble.NoRows, "Nr;Bezeichnung;Preis\n", "Preise.csv")]
    [InlineData(FileTrouble.DamagedAt, "[\n{\"nr\": 1},\n{\"nr\": ]", "Preise.json")]
    public async Task What_is_no_list_says_what_it_is(FileTrouble trouble, string content, string name) => await RefusedAsync(trouble, name, Encoding.UTF8.GetBytes(content));

    [DbFact]
    public async Task Every_workbook_that_cannot_be_read_says_why()
    {
        await RefusedAsync(FileTrouble.Password, "Preise.xlsx", Lists.WithPassword());
        await RefusedAsync(FileTrouble.Password, "Neuer.xlsx", Lists.WithPassword(version: 9));
        await RefusedAsync(FileTrouble.Password, "Fremder.xlsx", Lists.WithPassword(keyBits: 100));
        await RefusedAsync(FileTrouble.Damaged, "Kaputt.xlsx", Lists.WithPassword(saltSize: -1));
        await RefusedAsync(FileTrouble.Damaged, "Preise.xlsx", Lists.Xlsx()[..200]);
        await RefusedAsync(FileTrouble.Zip, "Preise.zip", Zip("Preise.csv"));
        await RefusedAsync(FileTrouble.OpenDocument, "Preise.ods", Zip("mimetype", "content.xml"));
    }

    /// <summary>A few hundred kilobytes that would fill the memory of the server.</summary>
    [DbFact]
    public async Task A_workbook_that_is_packed_too_tightly_is_never_unpacked()
    {
        await RefusedAsync(FileTrouble.PackedTooTightly, "Texte.xlsx", Lists.Bloated("sharedStrings", "sharedStrings.xml", 201));
        await RefusedAsync(FileTrouble.PackedTooTightly, "Umbenannt.xlsx", Lists.Bloated("sharedStrings", "texte.xml", 201)); // only the workbook says which part it is
        await RefusedAsync(FileTrouble.PackedTooTightly, "Formate.xlsx", Lists.Bloated("styles", "styles.xml", 201));
        await RefusedAsync(FileTrouble.Empty, "Blatt.xlsx", Lists.Bloated("worksheet", "blatt.xml", 201)); // a sheet may be that large
        await RefusedAsync(FileTrouble.PackedTooTightly, "Teile.xlsx", Zip([.. Enumerable.Range(0, Limits.PackedParts).Select(i => $"xl/{i}.xml").Prepend("xl/workbook.xml")]));
    }

    [DbFact]
    public async Task Json_that_does_not_fit_into_the_memory_is_not_opened()
    {
        var content = new byte[Limits.JsonFile + 1];
        content.AsSpan().Fill((byte)' ');
        content[0] = (byte)'[';
        await RefusedAsync(FileTrouble.JsonTooLarge, "Preise.json", content);
    }

    [DbFact]
    public async Task Of_a_very_wide_list_the_first_columns_are_kept()
    {
        var checker = await PersonAsync();
        var line = (string name) => string.Join(';', Enumerable.Range(1, 1200).Select(i => $"{name}{i}"));
        var delivery = await app.ReadAsync(checker, "Breit.csv", Encoding.UTF8.GetBytes(line("Merkmal ") + "\n" + line("w") + "\n" + line("x")));
        Assert.Equal((1200, 1000), (delivery.ColumnCount!.Value, delivery.Found!.Columns.Count));
        await RefusedAsync(FileTrouble.TooWide, "Zu breit.csv", Encoding.UTF8.GetBytes("a;b\n" + new string(';', 17_000) + "1"));
    }

    [DbFact]
    public async Task Long_texts_are_cut_in_the_samples_and_never_in_a_name()
    {
        var name = "Beschreibung " + new string('b', 300);
        var delivery = await app.ReadAsync(await PersonAsync(), "Lang.csv", Encoding.UTF8.GetBytes($"Artikel-Nr.;{name}\nA1;{new string('x', 100)}\nA2;kurz"));
        Assert.Equal(name, delivery.Found!.Columns[1].Name);
        Assert.Equal([new string('x', 60) + "…", "kurz"], delivery.Found.Columns[1].Samples.Select(sample => sample.Text));
        await RefusedAsync(FileTrouble.NoList, "Satz.csv", Encoding.UTF8.GetBytes($"Artikel-Nr.;{new string('b', Limits.ColumnName + 1)}\nA1;x\nA2;y"));
    }

    [DbFact]
    public async Task The_samples_know_what_they_are()
    {
        const string json = """[{ "sku": "P-1", "price": { "net": 39.5, "currency": "EUR" }, "weight": 1.25, "new": true }, { "sku": "P-2", "price": { "net": 12, "currency": "EUR" }, "weight": 1250, "new": false }]""";
        var found = (await app.ReadAsync(await PersonAsync(), "Pellin.json", Encoding.UTF8.GetBytes(json))).Found!.Columns;
        Assert.Equal(["sku", "price / net", "price / currency", "weight", "new"], found.Select(column => column.Name));
        Assert.Equal(["39,5", "12"], found[1].Samples.Select(sample => EngineText.Of("de", sample)));
        Assert.Equal(["1,25", "1250"], found[3].Samples.Select(sample => EngineText.Of("de", sample)));
        Assert.Equal(["1.25", "1250"], found[3].Samples.Select(sample => EngineText.Of("en", sample)));
        Assert.Equal(["Ja", "Nein"], found[4].Samples.Select(sample => EngineText.Of("de", sample)));
    }

    [DbFact]
    public async Task A_program_that_was_killed_goes_on_reading_and_gives_up_after_the_second_time()
    {
        var checker = await PersonAsync();
        var id = await SendAsync(checker);
        await KillAsync();
        Assert.False(await RunAsync()); // the dead one still holds it
        app.Clock.Move(Lease);
        Assert.True(await RunAsync());
        Assert.Equal(DeliveryState.Choosing, (await app.DeliveryAsync(id)).State);

        id = await SendAsync(checker);
        await KillAsync();
        app.Clock.Move(Lease);
        await KillAsync();
        app.Clock.Move(Lease);
        Assert.True(await RunAsync());
        var delivery = await app.DeliveryAsync(id);
        Assert.Equal((DeliveryState.Unreadable, FileTrouble.TooLargeForServer, null), (delivery.State, delivery.Reason!.Trouble, delivery.Kind));
        Assert.False(await RunAsync()); // and nobody tries it a third time
        Assert.Empty(await app.WithDbAsync(db => db.Jobs.Where(x => x.Subject == id).ToListAsync()));

        // what a killed program leaves behind
        async Task KillAsync()
        {
            var until = app.Clock.GetUtcNow().UtcDateTime + Lease;
            Assert.Equal(1, await app.WithDbAsync(db => db.Jobs.Where(x => x.Subject == id).ExecuteUpdateAsync(set => set
                .SetProperty(x => x.Lost, x => x.Lost + (x.State == JobState.Running ? 1 : 0)).SetProperty(x => x.State, JobState.Running).SetProperty(x => x.Attempt, x => x.Attempt + 1).SetProperty(x => x.LockedUntil, until))));
        }
    }

    [DbFact]
    public async Task When_the_memory_runs_out_the_file_is_too_large()
    {
        var id = await SendAsync(await PersonAsync());
        await FailAsync(id, new OutOfMemoryException());
        Assert.Equal((DeliveryState.Unreadable, FileTrouble.TooLargeForServer), await app.DeliveryAsync(id) is var delivery ? (delivery.State, delivery.Reason!.Trouble) : default);
    }

    [DbFact]
    public async Task Any_other_trouble_can_be_tried_once_more()
    {
        var checker = await PersonAsync();
        var id = await app.FailAsync(checker, "Falkner.csv");
        Assert.Equal(DeliveryState.Failed, (await app.DeliveryAsync(id)).State);

        await app.DeliveriesAsync(service => service.RetryAsync(checker, id));
        await Assert.ThrowsAsync<ConflictException>(() => app.DeliveriesAsync(service => service.RetryAsync(checker, id)));
        Assert.True(await RunAsync());
        Assert.Equal(DeliveryState.Choosing, (await app.DeliveryAsync(id)).State);
        Assert.Equal([LogAction.FileImported, LogAction.FileFailed, LogAction.FileRetried, LogAction.FileRead], (await app.LogAsync()).Where(line => line.DeliveryId == id).Select(line => line.Action));
    }

    [DbFact]
    public async Task A_delivery_that_nobody_reads_gets_its_job_again_and_what_belongs_to_nobody_goes()
    {
        var checker = await PersonAsync();
        var id = await SendAsync(checker);
        var gone = await SendAsync(checker);
        await app.WithDbAsync(db => db.Jobs.ExecuteDeleteAsync());
        await app.WithDbAsync(db => db.Deliveries.Where(x => x.Id == gone).ExecuteDeleteAsync());
        await CareAsync();
        await CareAsync(); // one job is enough
        Assert.Equal(id, Assert.Single(await app.WithDbAsync(db => db.Jobs.Where(x => x.Kind == "read").Select(x => x.Subject).ToListAsync())));
        await Store.Open(gone).DisposeAsync(); // it may be a file that is arriving right now

        var received = await Store.ReceiveAsync(new MemoryStream(Lists.Csv()), 1000, CancellationToken.None);
        app.Clock.Move(TimeSpan.FromDays(1) + Lease);
        await CareAsync();
        Assert.False(File.Exists(received!.Path));
        Assert.Throws<DirectoryNotFoundException>(() => Store.Open(gone));
        Assert.Equal(Lists.Csv(), await File.ReadAllBytesAsync(Path.Combine(Assert.Single(Aside(gone)), "original"))); // the database may be an old one that has come back
        app.Clock.Move(TimeSpan.FromDays(29));
        await CareAsync();
        Assert.Single(Aside(gone));
        app.Clock.Move(TimeSpan.FromDays(2));
        await CareAsync();
        Assert.Empty(Aside(gone));
        Assert.True(await RunAsync());
        Assert.Equal(DeliveryState.Choosing, (await app.DeliveryAsync(id)).State);

        Task CareAsync() => new Housekeeper(app.Scopes, app.Clock, NullLogger<Housekeeper>.Instance).ClearAsync(CancellationToken.None);
    }

    /// <summary>After an older database came back, new deliveries get the numbers of those it does not know.</summary>
    [DbFact]
    public async Task A_new_file_never_takes_the_place_of_another_one()
    {
        var checker = await PersonAsync();
        var id = await SendAsync(checker);
        Store.Keep((await Store.ReceiveAsync(new MemoryStream(Lists.Csv(5)), 10_000, CancellationToken.None))!, id);
        Assert.Equal(Lists.Csv(), await File.ReadAllBytesAsync(Path.Combine(Assert.Single(Aside(id)), "original")));
        Assert.True(await RunAsync());
        Assert.Equal(5, (await app.DeliveryAsync(id)).Rows);
    }

    private string[] Aside(long delivery) => Directory.GetDirectories(Path.Combine(app.DataFolder, "left"), delivery + "-*");

    private FileStore Store => app.Scopes.CreateScope().ServiceProvider.GetRequiredService<FileStore>();

    private async Task RefusedAsync(FileTrouble trouble, string name, byte[] content)
    {
        var delivery = await app.ReadAsync(await PersonAsync(), name, content);
        Assert.Equal((DeliveryState.Unreadable, trouble), (delivery.State, delivery.Reason?.Trouble ?? default));
        Assert.All(Languages.All, language => Assert.DoesNotContain('{', delivery.Reason!.Heading(language) + delivery.Reason.WayOut(language)));
        Assert.Null(delivery.Found);
    }

    private static byte[] Zip(params string[] parts)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var part in parts)
            {
                zip.CreateEntry(part);
            }
        }

        return stream.ToArray();
    }

    private async Task<long> SendAsync(Person actor) => Assert.Single((await app.SendAsync(actor, ("Falkner.csv", Lists.Csv()))).Added);

    private Task<bool> RunAsync() => app.WithAsync(sp => sp.GetRequiredService<JobRunner>().RunNextAsync("files", CancellationToken.None));

    private Task FailAsync(long id, Exception error) => app.WithAsync(async sp =>
    {
        var handler = sp.GetServices<IJobHandler>().Single(x => x.Kind == ReadHandler.Name);
        Assert.Null(await handler.FailAsync(new Job { Kind = ReadHandler.Name, Subject = id }, error));
        await sp.GetRequiredService<Infrastructure.Data.AppDbContext>().SaveChangesAsync();
        await app.WithDbAsync(db => db.Jobs.Where(x => x.Subject == id).ExecuteDeleteAsync());
    });

    private Task<Person> PersonAsync() => app.AddPersonAsync("R" + Guid.NewGuid().ToString("N")[..8], AppRole.Checker);
}
