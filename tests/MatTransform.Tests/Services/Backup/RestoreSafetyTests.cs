using System.Globalization;
using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Rights;
using MatTransform.Core.Backup;
using MatTransform.Core.Common;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Log;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Writing;
using MatTransform.Infrastructure.Backup;
using MatTransform.Infrastructure.Files;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MatTransform.Tests.Services.Backup;

/// <summary>What may happen while somebody restores: all of it is done, or nothing.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class RestoreSafetyTests(TestApp app) : IClassFixture<TestApp>
{
    [DbFact]
    public async Task A_file_that_is_no_good_changes_nothing()
    {
        var (person, _, file) = await ChangedAsync();
        var before = await StateAsync(person);
        var restored = await RestoredAsync();
        foreach (var (bytes, key) in new[] { (file[..(file.Length / 2)], "Rule.BackupDamaged"), (file[..^1], "Rule.BackupDamaged"), (Lists.Xlsx(), "Rule.BackupForeign"), ([], "Rule.BackupForeign") })
        {
            Assert.Equal(key, (await Assert.ThrowsAsync<RuleException>(() => app.RestoreAsync(person, bytes))).Key);
        }

        Assert.Equal("Rule.BackupTooLarge", (await Assert.ThrowsAsync<RuleException>(() => app.RestoreAsync(async restore =>
        {
            using var endless = new Endless();
            return await restore.ReceiveAsync(person, endless);
        }))).Key);
        Assert.Equal(before, await StateAsync(person));
        Assert.Equal(restored, await RestoredAsync());

        async Task<int> RestoredAsync() => (await app.LogAsync()).Count(line => line.Action == LogAction.BackupRestored);
    }

    [DbFact]
    public async Task What_has_changed_since_somebody_looked_is_shown_first()
    {
        var (person, known, file) = await ChangedAsync();
        var (source, view) = await LookAsync(person, file);
        await known.ChangeAsync(content => With(content, "name", new PutInFront("Neu")));
        var before = await StateAsync(person);
        await Assert.ThrowsAsync<ConflictException>(() => TakeAsync(person, source, view.Seen));
        Assert.Equal(before, await StateAsync(person));
        Assert.NotEqual(view.Seen, (await app.RestoreAsync(restore => restore.LookAsync(person, source))).Seen);
    }

    [DbFact]
    public async Task There_is_always_a_backup_of_what_was_here_or_nothing_is_done()
    {
        var (person, _, file) = await ChangedAsync();
        var (source, view) = await LookAsync(person, file);
        var before = await StateAsync(person);
        await app.WithAsync(async sp =>
        {
            var store = sp.GetRequiredService<FileStore>();
            var free = store.Free;
            store.Free = () => 0;
            try
            {
                Assert.Equal("Rule.RestoreBackup", (await Assert.ThrowsAsync<RuleException>(() => TakeAsync(person, source, view.Seen))).Key);
            }
            finally
            {
                store.Free = free;
            }
        });
        Assert.Equal(before, await StateAsync(person));

        await TakeAsync(person, source, view.Seen);
        Assert.NotEqual(before, await StateAsync(person));
        var kept = app.BackupFiles().First(line => line.Occasion == BackupOccasion.Before);
        await app.RestoreAsync(person, await app.BytesAsync(kept.Name)); // the way back
        Assert.Equal(Current(before), Current(await StateAsync(person)));
    }

    [DbFact]
    public async Task Two_people_who_restore_at_once_do_it_once()
    {
        var (person, known, file) = await ChangedAsync();
        var second = await app.ManagerAsync();
        var (first, other) = (await LookAsync(person, file), await LookAsync(second, file));
        Assert.Equal(first.View.Seen, other.View.Seen);
        Task<Exception?>[] both = [];
        await app.WhileAsync($"""select 1 from "SupplierProfile" where "Id" = {known.Profile} for update""", async waiting =>
        {
            both = [Record.ExceptionAsync(() => TakeAsync(person, first.Source, first.View.Seen)), Record.ExceptionAsync(() => TakeAsync(second, other.Source, other.View.Seen))];
            await waiting(2);
        });
        var errors = await Task.WhenAll(both);
        Assert.Single(errors, error => error is null);
        Assert.Single(errors, error => error is ConflictException);
        Assert.Equal(3, await known.VersionAsync());
    }

    [DbFact]
    public async Task A_list_that_is_calculated_at_that_moment_does_not_go_out_with_the_old_version()
    {
        var (person, known, file) = await ChangedAsync();
        await known.PutOutAsync((await known.SendAsync()).Id);
        await app.SendAsync(known.Person, ("jetzt.csv", System.Text.Encoding.UTF8.GetBytes(Known.List(known.Tag))));
        await app.NextAsync(); // it is read, and would go out by itself
        var delivery = await app.WithDbAsync(db => db.Deliveries.MaxAsync(x => x.Id));
        await app.BetweenAsync(delivery, () => app.RestoreAsync(person, file));
        await app.WorkAsync("files");
        var after = await app.DeliveryAsync(delivery);
        Assert.Equal((DeliveryState.Check, (long?)null), (after.State, after.WrittenRunId));
        Assert.Equal(3, (await known.RunAsync(delivery)).VersionNumber);
    }

    /// <summary>The rule of the backup comes into a unique index in which somebody else is just writing the same name, so the restore stands still in the middle of its work.</summary>
    [DbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_program_that_dies_in_the_middle_has_changed_nothing(bool dies)
    {
        var (person, known, _) = await ChangedAsync();
        var content = await app.ContentAsync(person);
        var (key, name) = ("d" + Guid.NewGuid().ToString("N")[..8], "Middle " + Guid.NewGuid().ToString("N")[..8]);
        var file = Backups.Write(content with
        {
            Targets = [.. content.Targets.Select(target => target with { Description = "Of the backup " + key })],
            Rules = [.. content.Rules, new BackupRule(key, name, RuleStage.Field, new RuleContent([new TidySpaces()]))],
        });
        var (source, view) = await LookAsync(person, file);
        var before = await StateAsync(person);
        var delivery = await app.DeliveryAsync(known.First);
        Task<Exception?>? restore = null;
        await app.WhileAsync($"""
            insert into "SavedRule" ("Key", "Name", "NameKey", "Stage", "Content", "Format", "CreateDate", "UpdateDate", "CreateUserId", "UpdateUserId")
            values ({"other"}, {name}, {NameKey.Of(name)}, 0, {EngineText}::json, 1, now(), now(), 0, 0)
            """, async waiting =>
        {
            restore = Record.ExceptionAsync(() => TakeAsync(person, source, view.Seen));
            await waiting(1);
            if (dies)
            {
                NpgsqlConnection.ClearAllPools(); // idle ones only
                await app.WithDbAsync(db => db.Database.SqlQuery<bool>($"""select pg_terminate_backend(pid) as "Value" from pg_stat_activity where datname = current_database() and wait_event_type = 'Lock'""").ToListAsync());
            }
        });
        Assert.Equal(dies, await restore! is not null);
        var after = await StateAsync(person);
        Assert.Equal(dies, before == after);
        if (dies)
        {
            await TakeAsync(person, source, view.Seen); // nothing is in the way of the next try
        }

        Assert.True(await app.WithDbAsync(db => db.Rules.AnyAsync(x => x.Key == key)));
        Assert.Equal((delivery.State, delivery.WrittenRunId), ((await app.DeliveryAsync(known.First)).State, (await app.DeliveryAsync(known.First)).WrittenRunId));
    }

    [DbFact]
    public async Task Somebody_who_lost_the_right_in_the_meantime_changes_nothing_and_a_sent_file_belongs_to_one_person()
    {
        var (person, _, file) = await ChangedAsync();
        var (source, view) = await LookAsync(person, file);
        var stranger = await app.ManagerAsync();
        Assert.Equal("Rule.BackupExpired", (await Assert.ThrowsAsync<RuleException>(() => app.RestoreAsync(restore => restore.LookAsync(stranger, source)))).Key);
        await Assert.ThrowsAsync<NotFoundException>(() => app.RestoreAsync(restore => restore.LookAsync(person, new RestoreSource(null, "../../x"))));
        var before = await StateAsync(stranger);
        await app.WithDbAsync(db => db.Accounts.Where(x => x.Id == person.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.Role, AppRole.Editor)));
        await Assert.ThrowsAsync<ForbiddenException>(() => TakeAsync(person, source, view.Seen));
        Assert.Equal(before, await StateAsync(stranger));

        var (late, seen) = await LookAsync(stranger, file);
        app.Clock.Move(TimeSpan.FromMinutes(61));
        Assert.Equal("Rule.BackupExpired", (await Assert.ThrowsAsync<RuleException>(() => TakeAsync(stranger, late, seen.Seen))).Key);
    }

    [DbFact]
    public async Task A_sent_file_is_gone_as_soon_as_it_has_been_taken_over()
    {
        var (person, _, file) = await ChangedAsync();
        var (source, view) = await LookAsync(person, file);
        await TakeAsync(person, source, view.Seen);
        Assert.Equal("Rule.BackupExpired", (await Assert.ThrowsAsync<RuleException>(() => app.RestoreAsync(restore => restore.LookAsync(person, source)))).Key);
    }

    [DbFact]
    public async Task Suppliers_who_have_exchanged_their_names_get_them_back()
    {
        var person = await app.ManagerAsync();
        var (one, two) = (await Known.BeginAsync(app), await Known.BeginAsync(app));
        var file = await app.BytesAsync(await app.BackUpAsync(person));
        await RenameAsync(one.Profile, "Between " + one.Tag);
        await RenameAsync(two.Profile, one.Name);
        await RenameAsync(one.Profile, two.Name);
        var draft = (await app.OpenAsync(person, one.First)).Id;
        await app.RestoreAsync(person, file);
        Assert.Equal(one.Name, await app.WithDbAsync(db => db.Drafts.Where(x => x.Id == draft).Select(x => x.Name).SingleAsync())); // whoever is at it sees it too
        Assert.Equal([one.Name, two.Name], await app.WithDbAsync(db => db.Profiles.Where(x => x.Id == one.Profile || x.Id == two.Profile).OrderBy(x => x.Id).Select(x => x.Name).ToListAsync()));

        Task RenameAsync(long id, string name) => app.WithDbAsync(db => db.Profiles.Where(x => x.Id == id).ExecuteUpdateAsync(set => set.SetProperty(x => x.Name, name).SetProperty(x => x.NameKey, NameKey.Of(name))));
    }

    [DbFact]
    public async Task The_files_stand_in_their_old_order_and_a_profile_belongs_to_its_old_target()
    {
        var person = await app.ManagerAsync();
        var (known, other) = (await Known.BeginAsync(app, formats: [new CsvFormat(), new JsonFormat(), new XmlFormat()]), await Known.BeginAsync(app));
        var (own, foreign) = (await TargetAsync(known), await TargetAsync(other));
        var before = await PlacesAsync();
        var file = await app.BytesAsync(await app.BackUpAsync(person));
        await known.ChangeAsync(content => With(content, "name", new PutInFront("Corrected ")));
        await app.WithDbAsync(db => db.Outputs.Where(x => x.TargetId == own).ExecuteUpdateAsync(set => set.SetProperty(x => x.Place, x => 10 - x.Place)));
        await app.WithDbAsync(db => db.Profiles.Where(x => x.Id == known.Profile).ExecuteUpdateAsync(set => set.SetProperty(x => x.TargetId, foreign)));
        Assert.NotEqual(before, await PlacesAsync());
        await app.RestoreAsync(person, file);
        Assert.Equal((before, own), (await PlacesAsync(), await TargetAsync(known)));

        Task<string> PlacesAsync() => app.WithDbAsync(async db => string.Join(' ', await db.Outputs.Where(x => x.TargetId == own).OrderBy(x => x.Place).Select(x => x.Key).ToListAsync()));
        Task<long> TargetAsync(Known one) => app.WithDbAsync(db => db.Profiles.Where(x => x.Id == one.Profile).Select(x => x.TargetId).SingleAsync());
    }

    /// <summary>Puts a step behind the others of a field.</summary>
    internal static ProfileContent With(ProfileContent content, string field, Step step) => ProfileEdit.AddStep(content, field, step, out _);

    private static string EngineText => MatTransform.Core.Documents.EngineJson.Write(new RuleContent([new TidySpaces()]));

    /// <summary>A supplier whose profile has changed since the backup was made.</summary>
    private async Task<(Person Person, Known Known, byte[] File)> ChangedAsync()
    {
        var person = await app.ManagerAsync();
        var known = await Known.BeginAsync(app);
        var file = await app.BytesAsync(await app.BackUpAsync(person));
        await known.ChangeAsync(content => With(content, "name", new PutInFront("X")));
        return (person, known, file);
    }

    private async Task<(RestoreSource Source, RestoreView View)> LookAsync(Person person, byte[] file)
    {
        var source = new RestoreSource(null, await app.SendAsync(person, file));
        return (source, await app.RestoreAsync(restore => restore.LookAsync(person, source)));
    }

    private Task<RestoreDone> TakeAsync(Person person, RestoreSource source, string seen) => app.RestoreAsync(restore => restore.RestoreAsync(person, source, RestorePlan.AllAreas, seen));

    private async Task<string> StateAsync(Person person)
    {
        var versions = await app.WithDbAsync(db => db.Versions.CountAsync());
        return Backups.Text(await app.ContentAsync(person)) + "\n" + versions.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>What holds, without the versions before: a way back is one version more.</summary>
    private static string Current(string state)
    {
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(state[..state.LastIndexOf('\n')]));
        var content = BackupReader.Read(stream, DateTime.UtcNow.AddYears(50));
        return string.Join('\n', content.Targets.Select(EngineJson.Write).Concat(content.Rules.Select(EngineJson.Write)).Concat(content.Profiles.Select(profile => profile.Name + EngineJson.Write(profile.Content with { Touched = [] }))));
    }

    /// <summary>More than anybody may send.</summary>
    private sealed class Endless : MemoryStream
    {
        private long _sent;

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            _sent += buffer.Length;
            return ValueTask.FromResult(_sent > 2 * Limits.Backup ? 0 : buffer.Length);
        }
    }
}
