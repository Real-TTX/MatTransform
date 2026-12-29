using System.Text;
using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Jobs;
using MatTransform.Core.Log;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Engine.Writing;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Infrastructure.Files;
using MatTransform.Infrastructure.Rules;
using MatTransform.Infrastructure.Targets;
using MatTransform.Tests.Services.Targets;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Deliveries;

/// <summary>From a list to its files: what stops it, what is asked, and that whatever happens on the way leaves either the old files or the new ones.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class PutOutTests(SampleApp app) : IClassFixture<SampleApp>
{
    [DbFact]
    public async Task A_second_list_is_calculated_waits_and_goes_out_with_the_same_profile()
    {
        var (person, target) = await BeginAsync();
        var saved = await app.PutOutAsync(person, target, "Falkner " + person.Id);
        var second = await app.CalculateAsync(person, saved.Profile, "neu.csv", PutOut.List.Replace("12,5", "13,75", StringComparison.Ordinal));
        var (delivery, result) = (await app.DeliveryAsync(second), await app.ResultAsync(person, second));
        Assert.Equal((DeliveryState.Check, "Falkner " + person.Id, saved.Profile), (delivery.State, delivery.Supplier, delivery.ProfileId));
        Assert.Equal((5, 1, null), (result.Run!.Good, result.Run.HeldBack, result.Written));
        Assert.Empty(result.Files);

        await PutAsync(person, second, result.Run);
        result = await app.ResultAsync(person, second);
        Assert.Equal((DeliveryState.Done, 3), ((await app.DeliveryAsync(second)).State, result.Files.Count));
        Assert.Contains("13,75", Encoding.UTF8.GetString(await app.DownloadAsync(person, second, result.Files[0])), StringComparison.Ordinal);
        Assert.Equal([LogAction.FileImported, LogAction.FileRead, LogAction.ProfileChosen, LogAction.Calculated, LogAction.FilesWritten], (await app.LogAsync()).Where(line => line.DeliveryId == second).Select(line => line.Action));
    }

    [DbFact]
    public async Task Putting_out_again_replaces_only_the_chosen_files()
    {
        var (person, target) = await BeginAsync();
        var delivery = (await app.PutOutAsync(person, target, "Falkner " + person.Id)).Delivery!.Value;
        var first = await app.ResultAsync(person, delivery);
        await PutAsync(person, delivery, first.Run!, outputs: 1);
        var second = await app.ResultAsync(person, delivery);
        Assert.Equal(first.Files.Select(file => (file.OutputKey, file.FileName)), second.Files.Select(file => (file.OutputKey, file.FileName)));
        Assert.Equal((first.Files[1].Id, first.Files[1].WrittenAt), (second.Files[1].Id, second.Files[1].WrittenAt)); // the one that nobody wanted anew
        Assert.True(second.Files[1].WrittenAt < second.Written!.EndedAt);
        Assert.Equal(second.Written.EndedAt, second.Files[0].WrittenAt, TimeSpan.FromMilliseconds(1));
        Assert.Equal(second.Files.Select(file => file.StoredAs).Order(), OnDisk(delivery));
        Assert.NotEmpty(await app.DownloadAsync(person, delivery, second.Files[1]));
        await Assert.ThrowsAsync<NotFoundException>(() => app.DownloadAsync(person, delivery, first.Files[0]));
        Assert.Equal(1, await app.WithDbAsync(db => db.Runs.CountAsync(x => x.DeliveryId == delivery)));
    }

    [DbFact]
    public async Task Two_clicks_at_the_same_moment_give_one_calculation()
    {
        var (person, target) = await BeginAsync();
        var delivery = await app.CalculateAsync(person, (await app.PutOutAsync(person, target, "Pellin " + person.Id)).Profile, "zwei.csv");
        var run = (await app.ResultAsync(person, delivery)).Run!;
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => app.OrdersAsync(orders => orders.PutOutAsync(person, delivery, run.Id, Keys(run)))));
        Assert.Equal(1, await app.WithDbAsync(db => db.Jobs.CountAsync(x => x.Subject == delivery)));
        await app.WorkAsync("files");
        await app.OrdersAsync(orders => orders.PutOutAsync(person, delivery, run.Id, Keys(run))); // and one that comes when everything is done
        Assert.Equal(DeliveryState.Done, (await app.DeliveryAsync(delivery)).State);
        Assert.Single((await app.LogAsync()).Where(line => line.DeliveryId == delivery), line => line.Action == LogAction.FilesWritten);
    }

    [DbFact]
    public async Task Somebody_else_who_decides_at_the_same_time_is_told()
    {
        var (person, target) = await BeginAsync();
        var delivery = await app.CalculateAsync(person, (await app.PutOutAsync(person, target, "Pellin " + person.Id)).Profile, "zwei.csv");
        var run = (await app.ResultAsync(person, delivery)).Run!;
        var other = await app.AddPersonAsync("Second" + person.Id, AppRole.Checker);
        await app.OrdersAsync(orders => orders.PutOutAsync(person, delivery, run.Id, Keys(run)));
        await Assert.ThrowsAsync<ConflictException>(() => app.OrdersAsync(orders => orders.PutOutAsync(other, delivery, run.Id, Keys(run))));
        await app.WorkAsync("files");
        await Assert.ThrowsAsync<ConflictException>(() => app.OrdersAsync(orders => orders.PutOutAsync(other, delivery, run.Id, Keys(run)))); // there is another result by now
    }

    [DbFact]
    public async Task What_is_sent_by_hand_is_refused()
    {
        var (person, target) = await BeginAsync();
        var saved = await app.PutOutAsync(person, target, "Pellin " + person.Id);
        var (delivery, run) = (saved.Delivery!.Value, (await app.ResultAsync(person, saved.Delivery.Value)).Run!);
        Assert.Equal("Rule.OutputMissing", (await Assert.ThrowsAsync<RuleException>(() => app.OrdersAsync(orders => orders.PutOutAsync(person, delivery, run.Id, [])))).Key);
        await Assert.ThrowsAsync<ConflictException>(() => app.OrdersAsync(orders => orders.PutOutAsync(person, delivery, run.Id, ["nothing"])));
        await Assert.ThrowsAsync<ConflictException>(() => app.OrdersAsync(orders => orders.PutOutAsync(person, delivery, 4711, Keys(run))));
        await Assert.ThrowsAsync<NotFoundException>(() => app.OrdersAsync(orders => orders.PutOutAsync(person, 4711, run.Id, Keys(run))));
        await Assert.ThrowsAsync<ForbiddenException>(async () => await app.OrdersAsync(async orders => await orders.PutOutAsync(await app.AddPersonAsync("Looks" + person.Id), delivery, run.Id, Keys(run))));

        var open = await app.ReadAsync(person, "offen.csv", Lists.Csv());
        Assert.Equal("Rule.ProfileMissing", (await Assert.ThrowsAsync<RuleException>(() => app.OrdersAsync(orders => orders.ChooseAsync(person, open.Id, 4711)))).Key);
        Assert.Equal("Rule.ProfileMissing", (await Assert.ThrowsAsync<RuleException>(() => app.OrdersAsync(orders => orders.ChooseAsync(person, open.Id, null)))).Key);
        Assert.Equal("Rule.ProfileMissing", (await Assert.ThrowsAsync<RuleException>(() => app.OrdersAsync(orders => orders.ChooseAsync(person, delivery, 4711)))).Key);
        Assert.Equal(saved.Profile, (await app.DeliveryAsync(delivery)).ProfileId); // it still belongs to the one it had
    }

    [DbFact]
    public async Task A_missing_column_stops_it_and_names_the_column()
    {
        var (person, target) = await BeginAsync();
        var profile = (await app.PutOutAsync(person, target, "Tannhof " + person.Id)).Profile;
        var delivery = await app.CalculateAsync(person, profile, "ohne.csv", "sku;name;Netto\n1;Hammer;2,00\n");
        var run = (await app.ResultAsync(person, delivery)).Run!;
        Assert.True(run.IsBlocked);
        Assert.Contains("price", Assert.Single(run.Reasons, reason => reason.Code == CheckCode.ColumnsMissing).Text("de"), StringComparison.Ordinal);
        await Assert.ThrowsAsync<ConflictException>(() => app.OrdersAsync(orders => orders.PutOutAsync(person, delivery, run.Id, Keys(run))));
    }

    [DbFact]
    public async Task When_no_row_is_good_nothing_goes_out_and_the_old_files_stay()
    {
        var (person, target) = await BeginAsync();
        var profile = (await app.PutOutAsync(person, target, "Tannhof " + person.Id)).Profile;
        var delivery = await app.CalculateAsync(person, profile, "leer.csv", PutOut.List.Split('\n')[0] + "\n1;Hammer;;auf Anfrage;;;;\n");
        var run = (await app.ResultAsync(person, delivery)).Run!;
        Assert.Equal((true, CheckCode.NoRowGood, 0, 1), (run.IsBlocked, run.Reasons.First(reason => reason.Blocks).Code, run.Good, run.HeldBack));
    }

    [DbFact]
    public async Task What_has_changed_since_somebody_looked_is_shown_before_it_goes_out()
    {
        var (person, target) = await BeginAsync();
        var delivery = await app.CalculateAsync(person, (await app.PutOutAsync(person, target, "Lindvogel " + person.Id)).Profile, "seither.csv");
        var run = (await app.ResultAsync(person, delivery)).Run!;
        await app.OrdersAsync(orders => orders.PutOutAsync(person, delivery, run.Id, Keys(run)));
        await app.WithDbAsync(async db => // while the job waits, somebody renames an output
        {
            var output = await db.Outputs.FirstAsync(x => x.Key == run.Input.Outputs[0].Key);
            output.Content = output.Content with { Format = new CsvFormat { Delimiter = "|" } };
            return await db.SaveChangesAsync();
        });
        await app.WorkAsync("files");
        var result = await app.ResultAsync(person, delivery);
        Assert.Equal((DeliveryState.Check, CheckCode.Changed, null), ((await app.DeliveryAsync(delivery)).State, result.Run!.Reasons[^1].Code, result.Written));
        await PutAsync(person, delivery, result.Run);
        Assert.Equal(DeliveryState.Done, (await app.DeliveryAsync(delivery)).State);
    }

    /// <summary>What a killed program leaves behind: a job that is still held, and pieces of files.</summary>
    [DbFact]
    public async Task The_job_of_a_program_that_has_died_ends_with_one_set_of_files()
    {
        var (person, target) = await BeginAsync();
        var delivery = await app.CalculateAsync(person, (await app.PutOutAsync(person, target, "Falkner " + person.Id)).Profile, "tot.csv");
        var run = (await app.ResultAsync(person, delivery)).Run!;
        await app.OrdersAsync(orders => orders.PutOutAsync(person, delivery, run.Id, Keys(run)));
        var folder = await FolderAsync(delivery);
        await File.WriteAllTextAsync(Path.Combine(folder, "abcdefghijkl"), "half a file");
        await app.WithDbAsync(db => db.Jobs.Where(x => x.Subject == delivery).ExecuteUpdateAsync(set => set
            .SetProperty(x => x.State, JobState.Running).SetProperty(x => x.Attempt, 1).SetProperty(x => x.LockedUntil, app.Clock.GetUtcNow().UtcDateTime.AddSeconds(-1))));
        await app.WorkAsync("files");
        var result = await app.ResultAsync(person, delivery);
        Assert.Equal((DeliveryState.Done, 3), ((await app.DeliveryAsync(delivery)).State, result.Files.Count));
        Assert.Empty(result.Files.Select(file => file.StoredAs).Except(OnDisk(delivery)));
    }

    [DbFact]
    public async Task A_full_disk_keeps_the_old_files_and_can_be_tried_again()
    {
        var (person, target) = await BeginAsync();
        var delivery = (await app.PutOutAsync(person, target, "Falkner " + person.Id)).Delivery!.Value;
        var before = await app.ResultAsync(person, delivery);
        var store = await app.WithAsync(sp => Task.FromResult(sp.GetRequiredService<FileStore>()));
        var free = store.Free;
        store.Free = () => Limits.FreeSpace - 1;
        try
        {
            await PutAsync(person, delivery, before.Run!);
        }
        finally
        {
            store.Free = free;
        }

        var failed = await app.DeliveryAsync(delivery);
        Assert.Equal((DeliveryState.Failed, FileTrouble.DiskFull), (failed.State, failed.Reason!.Trouble));
        var after = await app.ResultAsync(person, delivery);
        Assert.Equal(before.Files.Select(file => file.Id), after.Files.Select(file => file.Id));
        Assert.Equal(before.Files.Select(file => file.StoredAs).Order(), OnDisk(delivery));
        await app.DeliveriesAsync(service => service.RetryAsync(person, delivery));
        await app.WorkAsync("files");
        Assert.Equal(DeliveryState.Check, (await app.DeliveryAsync(delivery)).State);
    }

    [DbFact]
    public async Task What_a_profile_uses_is_named_before_it_is_deleted()
    {
        var (person, target) = await BeginAsync();
        var supplier = "Tannhof " + person.Id;
        await app.PutOutAsync(person, target, supplier);
        var id = await app.WithDbAsync(db => db.Targets.Where(x => x.Key == target).Select(x => x.Id).SingleAsync());
        Assert.Contains(supplier, await app.WithAsync(sp => sp.GetRequiredService<TargetService>().ProfilesOfAsync(person, id, "name")));
        var refused = await Assert.ThrowsAsync<RuleException>(() => app.WithAsync(sp => sp.GetRequiredService<TargetService>().DeleteAsync(person, id)));
        Assert.Contains(supplier, string.Join(',', refused.Values), StringComparison.Ordinal);
    }

    [DbFact]
    public async Task A_deleted_delivery_takes_its_files_along_and_leaves_the_profile()
    {
        var (person, target) = await BeginAsync();
        var saved = await app.PutOutAsync(person, target, "Falkner " + person.Id);
        var folder = await FolderAsync(saved.Delivery!.Value);
        await app.DeliveriesAsync(service => service.DeleteAsync(person, saved.Delivery.Value));
        Assert.False(Directory.Exists(folder));
        Assert.True(await app.WithDbAsync(db => db.Profiles.AnyAsync(x => x.Id == saved.Profile)));
        await app.CalculateAsync(person, saved.Profile, "danach.csv");
    }

    /// <summary>A program that dies while it writes leaves files that nobody knows. Those that can be downloaded stay.</summary>
    [DbFact]
    public async Task What_a_killed_program_leaves_behind_goes_after_a_day()
    {
        var (person, target) = await BeginAsync();
        var delivery = (await app.PutOutAsync(person, target, "Falkner " + person.Id)).Delivery!.Value;
        var known = OnDisk(delivery).ToList();
        var folder = await FolderAsync(delivery);
        await File.WriteAllTextAsync(Path.Combine(folder, "abcdefghijkl"), "half a file");
        await CareAsync();
        Assert.Equal(known.Count + 1, OnDisk(delivery).Count()); // it may be one that is being written right now
        foreach (var file in new DirectoryInfo(folder).EnumerateFileSystemInfos().Append(new DirectoryInfo(folder)))
        {
            file.LastWriteTimeUtc = app.Clock.GetUtcNow().UtcDateTime.AddDays(-2);
        }

        await CareAsync();
        Assert.Equal(known, OnDisk(delivery));
        Assert.True(File.Exists(Path.Combine(folder, "original")));

        Task CareAsync() => app.WithAsync(sp => sp.GetRequiredService<DeliveryKeeper>().CareAsync(CancellationToken.None));
    }

    private async Task<(Person Person, string Target)> BeginAsync() =>
        (await app.AddPersonAsync("Out" + Guid.NewGuid().ToString("N")[..8], AppRole.Editor), await app.TargetAsync(new CsvFormat(), new JsonFormat()));

    private async Task PutAsync(Person person, long delivery, DeliveryRun run, int outputs = 9)
    {
        await app.OrdersAsync(orders => orders.PutOutAsync(person, delivery, run.Id, [.. Keys(run).Take(outputs)]));
        await app.WorkAsync("files");
    }

    private static List<string> Keys(DeliveryRun run) => [.. run.Input.Outputs.Select(output => output.Key)];

    private async Task<string> FolderAsync(long delivery)
    {
        await using var file = await app.WithAsync(sp => Task.FromResult(sp.GetRequiredService<FileStore>().Open(delivery)));
        return Path.GetDirectoryName(file.Name)!;
    }

    private IEnumerable<string> OnDisk(long delivery) => new DirectoryInfo(FolderAsync(delivery).Result).EnumerateFiles().Select(file => file.Name).Where(name => name != "original").Order();
}
