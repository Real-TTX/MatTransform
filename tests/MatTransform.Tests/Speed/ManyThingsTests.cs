using System.Diagnostics;
using System.Globalization;
using MatTransform.Core.Accounts;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Infrastructure.Backup;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Xunit.Abstractions;

namespace MatTransform.Tests.Speed;

/// <summary>What a large installation asks of the night: a backup of 300 profiles with 20 versions each, and the care for 5,000 deliveries. It only fails far away from what is usual.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class ManyThingsTests(TestDatabases databases, ITestOutputHelper output) : IAsyncLifetime
{
    private const int Profiles = 300;
    private readonly TestApp _app = new(databases); // each test counts everything there is

    public Task InitializeAsync() => _app.InitializeAsync();

    public Task DisposeAsync() => _app.DisposeAsync();

    [SpeedTheory]
    [InlineData(20, 20)]
    public async Task Many_profiles_are_backed_up_and_restored(int versions, int fields)
    {
        var person = await _app.ManagerAsync();
        var known = await Known.BeginAsync(_app);
        await _app.WithDbAsync(async db =>
        {
            var profile = await db.Profiles.SingleAsync(x => x.Id == known.Profile);
            var first = await db.Versions.SingleAsync(x => x.ProfileId == profile.Id);
            first.Content = Large(first.Content, fields);
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlAsync($"""
                insert into "SupplierProfile" overriding system value select (jsonb_populate_record(one, jsonb_build_object('Id', nextval(pg_get_serial_sequence('"SupplierProfile"', 'Id')), 'Key', 'copy' || place, 'Name', 'Pellin ' || place, 'NameKey', upper('Pellin ' || place), 'CurrentVersionId', null))).*
                from "SupplierProfile" one, generate_series(2, {Profiles}) place where one."Id" = {profile.Id}
                """);
            await db.Database.ExecuteSqlAsync($"""
                insert into "ProfileVersion" overriding system value select (jsonb_populate_record(one, jsonb_build_object('Id', nextval(pg_get_serial_sequence('"ProfileVersion"', 'Id')), 'ProfileId', profile."Id", 'Number', number))).*
                from "ProfileVersion" one, "SupplierProfile" profile, generate_series(1, {versions}) number where one."Id" = {first.Id} and (profile."Id" <> {profile.Id} or number > 1)
                """);
            return await db.Database.ExecuteSqlAsync($"""update "SupplierProfile" set "CurrentVersionId" = (select "Id" from "ProfileVersion" where "ProfileId" = "SupplierProfile"."Id" order by "Number" desc limit 1)""");
        });

        var (name, make) = await TimedAsync(() => _app.BackUpAsync(person));
        var file = await _app.BytesAsync(name);
        var source = new RestoreSource(name, null);
        var (_, look) = await TimedAsync(() => _app.RestoreAsync(restore => restore.LookAsync(person, source)));
        var other = new TestApp(databases);
        await other.InitializeAsync();
        try
        {
            var manager = await other.ManagerAsync();
            var (done, all) = await TimedAsync(() => other.RestoreAsync(manager, file));
            Assert.True(done.New > Profiles);
            Assert.Equal(Profiles * versions, await other.WithDbAsync(db => db.Versions.CountAsync()));
            var (again, same) = await TimedAsync(() => other.RestoreAsync(manager, file));
            Assert.Equal(new RestoreDone(0, 0), again);
            Report($"{Profiles} profiles with {versions} versions and {fields} fields: {file.Length / 1024 / 1024} MB, made in {make:0.0} s, compared in {look:0.0} s, looked at and restored into an empty installation in {all:0.0} s, once more in {same:0.0} s");
            Assert.True(make < 30 && all < 120, "It takes too long.");
        }
        finally
        {
            await other.DisposeAsync();
        }
    }

    [SpeedTheory]
    [InlineData(5_000)]
    public async Task Old_deliveries_are_cleared(int count)
    {
        var known = await Known.BeginAsync(_app);
        await _app.CopyAsync(known.First, count);
        var (_, nothing) = await TimedAsync(async () =>
        {
            await _app.WithDbAsync(db => db.Settings.ExecuteUpdateAsync(set => set.SetProperty(x => x.KeepDeliveries, 0)));
            await _app.CareAsync();
            return 0;
        });
        await _app.WithDbAsync(db => db.Settings.ExecuteUpdateAsync(set => set.SetProperty(x => x.KeepDeliveries, 50)));
        var (_, time) = await TimedAsync(async () =>
        {
            await _app.CareAsync();
            return 0;
        });
        Assert.InRange(await _app.WithDbAsync(db => db.Deliveries.CountAsync(x => x.ProfileId == known.Profile)), 50, 52);
        Report($"{count} deliveries: {time:0.0} s until 50 are left, {nothing:0.0} s when all of them stay");
        Assert.True(time < 120, $"It takes {time} s.");
    }

    /// <summary>A profile as somebody makes it for a list with many columns: some steps for each of them.</summary>
    private static ProfileContent Large(ProfileContent content, int fields) => content with
    {
        Profile = content.Profile with
        {
            Fields = [.. content.Profile.Fields, .. Enumerable.Range(content.Profile.Fields.Count, Math.Max(0, fields - content.Profile.Fields.Count))
                .Select(i => new FieldMapping("field" + i, $"Column {i} of the list") { Steps = [new TidySpaces(), new RemoveText("€"), new ReplaceText("Stk.", "Stück"), new WhenEmpty("0")] })],
        },
    };

    private static async Task<(T Result, double Seconds)> TimedAsync<T>(Func<Task<T>> work)
    {
        var clock = Stopwatch.StartNew();
        var result = await work();
        return (result, clock.Elapsed.TotalSeconds);
    }

    private void Report(FormattableString text)
    {
        using var process = Process.GetCurrentProcess();
        var memory = process.PeakWorkingSet64 / 1024 / 1024;
        output.WriteLine(text.ToString(CultureInfo.InvariantCulture) + $", at most {memory} MB with the test beside it");
        Assert.True(memory < 1500, $"{memory} MB.");
    }
}
