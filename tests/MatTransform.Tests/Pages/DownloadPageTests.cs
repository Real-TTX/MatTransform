using System.IO.Compression;
using System.Net;
using MatTransform.Core.Accounts;
using MatTransform.Core.Rights;
using MatTransform.Engine.Writing;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Infrastructure.Files;
using MatTransform.Tests.Support;
using MatUi.Razor;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Pages;

/// <summary>The files of a delivery that a browser takes home.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class DownloadPageTests(TestApp app) : IClassFixture<TestApp>
{
    [DbFact]
    public async Task All_files_come_in_one_when_there_are_several()
    {
        var (person, target) = await BeginAsync();
        var delivery = (await app.PutOutAsync(person, target, "Tannhof " + person.Id)).Delivery!.Value;
        var files = (await app.ResultAsync(person, delivery)).Files;
        using var browser = await app.BrowserAsync(person);
        var here = $"/deliveries/{delivery}";
        Assert.Contains($"href=\"{here}/files\"", (await browser.GetAsync(here)).Html, StringComparison.Ordinal);
        var answer = await browser.GetAsync(here + "/files");
        Assert.Equal((HttpStatusCode.OK, $"Tannhof {person.Id}.zip", "application/zip"), (answer.Status, answer.File, answer.Type));
        var pack = await app.WithAsync(async sp => (await sp.GetRequiredService<ResultService>().OpenAllAsync(person, delivery)).Files);
        using var bytes = new MemoryStream();
        await FilePack.WriteAsync(bytes, pack, UiDates.Local);
        using (var zip = new ZipArchive(bytes))
        {
            Assert.Equal(files.Select(file => file.FileName), zip.Entries.Select(entry => entry.FullName));
            Assert.Equal(files.Select(file => file.Size), zip.Entries.Select(entry => entry.Length));
            Assert.All(zip.Entries, entry => Assert.InRange(entry.LastWriteTime.DateTime, UiDates.Local(files[0].WrittenAt).AddSeconds(-3), UiDates.Local(files[0].WrittenAt).AddMinutes(1)));
        }

        // one that the disk has lost is left out, and for a single one nobody needs a ZIP
        foreach (var file in files.Skip(1))
        {
            await app.WithDbAsync(db => db.Files.Where(x => x.Id == file.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.StoredAs, "gone")));
        }

        Assert.DoesNotContain($"href=\"{here}/files\"", (await browser.GetAsync(here)).Html, StringComparison.Ordinal);
        await app.WithDbAsync(db => db.Files.Where(x => x.Id == files[0].Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.StoredAs, "gone")));
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync(here + "/files")).Status);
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

    private async Task<(Person Person, string Target)> BeginAsync() =>
        (await app.AddPersonAsync("Files" + Guid.NewGuid().ToString("N")[..8], AppRole.Editor), await app.TargetAsync(new CsvFormat(), new JsonFormat()));
}
