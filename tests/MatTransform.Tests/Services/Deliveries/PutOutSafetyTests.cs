using System.Text;
using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Jobs;
using MatTransform.Core.Rights;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Writing;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Infrastructure.Files;
using MatTransform.Infrastructure.Jobs;
using MatTransform.Infrastructure.Profiles;
using MatTransform.Tests.Services.Targets;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Deliveries;

/// <summary>What nobody sees as long as it works: nothing goes out twice, incomplete or without the right to it.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class PutOutSafetyTests(SampleApp app) : IClassFixture<SampleApp>
{
    /// <summary>The second row has no name of its own, an EAN that is only odd, and a price that nobody can read.</summary>
    private const string Odd = "sku;name;gtin;price\n1;Hammer;4006381333931;2,00\n2;;4006381333932;auf Anfrage\n";

    [DbFact]
    public async Task A_row_that_stays_out_is_kept_as_the_file_has_it_with_the_reasons_and_without_the_hints()
    {
        var (person, target) = await BeginAsync(new CsvFormat());
        var draft = await app.BeginAsync(person, target, "Falkner " + person.Id, Odd);
        await app.BenchAsync(service => service.ChangeAsync(person, draft, 1, (content, _) => content with { Profile = content.Profile with { RowRules = [new FillFromAbove("name")] } }));
        var saved = await app.SaveAsync(person, draft);
        await app.WorkAsync("files");
        var result = await app.ResultAsync(person, saved.Delivery!.Value);
        Assert.Equal((1, 1), (result.Written!.Good, result.Written.HeldBack));
        Assert.Equal("\uFEFFZeile;Grund;sku;name;gtin;price\r\n3;Preis netto: „auf Anfrage“ ist keine Zahl;2;;4006381333932;auf Anfrage\r\n",
            Encoding.UTF8.GetString(await app.DownloadAsync(person, saved.Delivery.Value, result.Rest!)));

        var row = Assert.Single(result.Written.Held.Rows);
        Assert.Equal((3, "price"), (row.Number, Assert.Single(row.Reasons).Field));
        Assert.Equal(["2", null, "4006381333932", "auf Anfrage"], row.Cells.Select(cell => cell?.Text));
        Assert.Equal(["sku", "name", "gtin", "price"], result.Written.Held.Columns);
    }

    [DbFact]
    public async Task No_two_files_of_a_delivery_have_the_same_name()
    {
        var (person, target) = await BeginAsync(new CsvFormat(), new CsvFormat(), new CsvFormat());
        await app.WithDbAsync(async db =>
        {
            var outputs = await db.Outputs.Where(output => db.Targets.Any(x => x.Id == output.TargetId && x.Key == target)).OrderBy(output => output.Place).ToListAsync();
            outputs[0].Content = outputs[0].Content with { FileName = "Preise" };
            outputs[1].Content = outputs[1].Content with { FileName = "preise" };
            outputs[2].Content = outputs[2].Content with { FileName = "{lieferant} {datum} Zeilen mit Fehler" };
            return await db.SaveChangesAsync();
        });
        var supplier = "Falkner " + person.Id;
        var delivery = (await app.PutOutAsync(person, target, supplier)).Delivery!.Value;
        var names = (await app.ResultAsync(person, delivery)).Files.Select(file => file.FileName).ToList();
        Assert.Equal(["Preise A.csv", "preise B.csv"], names.Take(2));
        Assert.Matches($"^{supplier} [0-9-]+ Zeilen mit Fehler\\.csv$", names[2]);
        Assert.Matches($"^{supplier} [0-9-]+ Zeilen mit Fehler \\(2\\)\\.csv$", names[3]);
    }

    /// <summary>The page is still open, and in the meantime somebody has taken the right away.</summary>
    [DbFact]
    public async Task Whoever_has_lost_the_right_decides_nothing_any_more()
    {
        var (person, target) = await BeginAsync(new CsvFormat());
        var (saved, other) = (await app.PutOutAsync(person, target, "Pellin " + person.Id), await app.PutOutAsync(person, target, "Falkner " + person.Id));
        var delivery = await app.CalculateAsync(person, saved.Profile, "zwei.csv");
        var open = await app.ReadAsync(person, "drei.csv", Lists.Csv());
        var run = (await app.ResultAsync(person, delivery)).Run!;
        await app.WithDbAsync(db => db.Accounts.Where(x => x.Id == person.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.Role, AppRole.Viewer)));
        await Assert.ThrowsAsync<ForbiddenException>(() => app.OrdersAsync(orders => orders.PutOutAsync(person, delivery, run.Id, Keys(run))));
        await Assert.ThrowsAsync<ForbiddenException>(() => app.OrdersAsync(orders => orders.ChooseAsync(person, open.Id, saved.Profile)));
        await Assert.ThrowsAsync<ForbiddenException>(() => app.OrdersAsync(orders => orders.ChooseAsync(person, delivery, other.Profile)));
        Assert.Equal((DeliveryState.Check, DeliveryState.Choosing), ((await app.DeliveryAsync(delivery)).State, (await app.DeliveryAsync(open.Id)).State));
    }

    /// <summary>A worker was so slow that another one has taken the job over. What it brings in the end does not count.</summary>
    [DbFact]
    public async Task A_worker_that_has_lost_its_job_changes_nothing()
    {
        var (person, target) = await BeginAsync(new CsvFormat());
        var delivery = (await app.PutOutAsync(person, target, "Falkner " + person.Id)).Delivery!.Value;
        var before = await app.ResultAsync(person, delivery);
        await app.OrdersAsync(orders => orders.PutOutAsync(person, delivery, before.Run!.Id, Keys(before.Run)));
        await app.WithDbAsync(db => db.Jobs.Where(x => x.Subject == delivery).ExecuteUpdateAsync(set => set
            .SetProperty(x => x.State, JobState.Running).SetProperty(x => x.Attempt, 2).SetProperty(x => x.LockedUntil, app.Clock.GetUtcNow().UtcDateTime.AddMinutes(5))));
        var job = await app.WithDbAsync(db => db.Jobs.AsNoTracking().SingleAsync(x => x.Subject == delivery));
        job.Attempt = 1;
        await RunAsync(job);
        Assert.Equal(DeliveryState.Calculating, (await app.DeliveryAsync(delivery)).State);
        Assert.Equal(before.Files.Select(file => file.Id), (await app.ResultAsync(person, delivery)).Files.Select(file => file.Id));

        job.Attempt = 2;
        await RunAsync(job);
        Assert.Equal(DeliveryState.Done, (await app.DeliveryAsync(delivery)).State);
        await app.WithDbAsync(db => db.Jobs.Where(x => x.Subject == delivery).ExecuteDeleteAsync());
    }

    [DbFact]
    public async Task A_list_that_has_taken_the_program_down_twice_is_not_tried_again()
    {
        var (person, target) = await BeginAsync(new CsvFormat());
        var delivery = (await app.PutOutAsync(person, target, "Falkner " + person.Id)).Delivery!.Value;
        var before = await app.ResultAsync(person, delivery);
        await app.OrdersAsync(orders => orders.PutOutAsync(person, delivery, before.Run!.Id, Keys(before.Run)));
        await app.WithDbAsync(db => db.Jobs.Where(x => x.Subject == delivery).ExecuteUpdateAsync(set => set.SetProperty(x => x.Lost, 2)));
        await app.WorkAsync("files");
        var after = await app.DeliveryAsync(delivery);
        Assert.Equal((DeliveryState.Failed, FileTrouble.TooLargeForServer), (after.State, after.Reason!.Trouble));
        Assert.Equal(before.Files.Select(file => file.Id), (await app.ResultAsync(person, delivery)).Files.Select(file => file.Id));
    }

    [DbFact]
    public async Task Nothing_is_saved_while_the_list_is_being_calculated()
    {
        var (person, target) = await BeginAsync(new CsvFormat());
        var saved = await app.PutOutAsync(person, target, "Tannhof " + person.Id);
        var draft = await app.ReopenAsync(person, saved.Delivery!.Value);
        var revision = (await app.OutputAsync(person, draft)).Draft.Revision;
        var run = (await app.ResultAsync(person, saved.Delivery.Value)).Run!;
        await app.OrdersAsync(orders => orders.PutOutAsync(person, saved.Delivery.Value, run.Id, Keys(run)));
        Assert.Equal("Rule.StillCalculating", (await Assert.ThrowsAsync<RuleException>(() => app.SaveAsync(person, draft, new SaveOrder(revision)))).Key);
        await app.WorkAsync("files");
        Assert.Equal(1, await app.WithDbAsync(db => db.Versions.CountAsync(x => x.ProfileId == saved.Profile)));
        Assert.Equal(2, (await app.SaveAsync(person, draft, new SaveOrder(revision))).Number);
        await app.WorkAsync("files");
    }

    [DbFact]
    public async Task A_file_with_another_number_of_articles_than_were_counted_is_refused()
    {
        var (person, target) = await BeginAsync(new CsvFormat());
        var input = (await app.ResultAsync(person, (await app.PutOutAsync(person, target, "Pellin " + person.Id)).Delivery!.Value)).Run!.Input;
        using var table = SourceTable.Open(new MemoryStream(Encoding.UTF8.GetBytes(PutOut.List)), "Pellin.csv");
        Assert.Throws<InvalidOperationException>(() => new RunPass(table, input, _ => { }).Write(input.Outputs[0], Stream.Null)); // nothing was counted
        var pass = new RunPass(table, input, _ => { });
        pass.Count();
        Assert.Equal(5, pass.Write(input.Outputs[0], Stream.Null).Rows);
    }

    /// <summary>What a killed program was writing goes at the next start, and nobody waits a day for it. What a running job writes stays.</summary>
    [DbFact]
    public async Task Half_files_go_as_soon_as_nobody_writes_them()
    {
        var (person, target) = await BeginAsync(new CsvFormat());
        var delivery = (await app.PutOutAsync(person, target, "Falkner " + person.Id)).Delivery!.Value;
        var run = (await app.ResultAsync(person, delivery)).Run!;
        await app.OrdersAsync(orders => orders.PutOutAsync(person, delivery, run.Id, Keys(run)));
        await app.WithDbAsync(db => db.Jobs.Where(x => x.Subject == delivery).ExecuteUpdateAsync(set => set
            .SetProperty(x => x.State, JobState.Running).SetProperty(x => x.Attempt, 2).SetProperty(x => x.LockedUntil, app.Clock.GetUtcNow().UtcDateTime.AddMinutes(5))));
        var job = await app.WithDbAsync(db => db.Jobs.Where(x => x.Subject == delivery).Select(x => x.Id).SingleAsync());
        var temp = Path.Combine(app.DataFolder, "tmp");
        string[] left = [$"run-{job}-1~a", "run-999999-1~b"];
        string[] working = [$"run-{job}-2~c", "ASPNETCORE_upload.tmp"];
        foreach (var name in left.Concat(working))
        {
            await File.WriteAllTextAsync(Path.Combine(temp, name), "half a file");
        }

        await app.WithAsync(sp => sp.GetRequiredService<DeliveryKeeper>().CareAsync(CancellationToken.None));
        Assert.Equal(working.Order(StringComparer.Ordinal), Directory.EnumerateFiles(temp).Select(Path.GetFileName).Order(StringComparer.Ordinal));

        await app.WithDbAsync(db => db.Jobs.Where(x => x.Id == job).ExecuteUpdateAsync(set => set.SetProperty(x => x.LockedUntil, app.Clock.GetUtcNow().UtcDateTime.AddSeconds(-1)))); // it has died too
        await app.WorkAsync("files");
        Assert.Equal(["ASPNETCORE_upload.tmp"], Directory.EnumerateFiles(temp).Select(Path.GetFileName));
        File.Delete(Path.Combine(temp, "ASPNETCORE_upload.tmp"));
        Assert.Equal(DeliveryState.Done, (await app.DeliveryAsync(delivery)).State);
    }

    private Task RunAsync(Job job) => app.WithAsync(sp => sp.GetServices<IJobHandler>().Single(handler => handler.Kind == RunHandler.Name).RunAsync(job, CancellationToken.None));

    private async Task<(Person Person, string Target)> BeginAsync(params OutputFormat[] formats) =>
        (await app.AddPersonAsync("Safe" + Guid.NewGuid().ToString("N")[..8], AppRole.Editor), await app.TargetAsync(formats));

    private static List<string> Keys(DeliveryRun run) => [.. run.Input.Outputs.Select(output => output.Key)];
}
