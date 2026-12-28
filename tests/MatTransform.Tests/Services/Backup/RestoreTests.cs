using System.Text;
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
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Writing;
using MatTransform.Infrastructure.Backup;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Infrastructure.Targets;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Backup;

/// <summary>Restoring a backup on another installation and on the same one.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class RestoreTests(TestApp app, TestDatabases databases) : IClassFixture<TestApp>
{
    [DbFact]
    public async Task An_empty_installation_has_everything_again_and_writes_the_same_files()
    {
        var person = await app.ManagerAsync();
        var known = await Known.BeginAsync(app, formats: [new CsvFormat(), new JsonFormat(), new XmlFormat()]);
        for (var i = 0; i < Limits.VersionsInABackup + 2; i++)
        {
            await known.ChangeAsync(content => content with { AlwaysAsk = i % 2 == 0 });
        }

        await RuleAsync(app, "shared", RuleStage.Field, new RuleContent([new RemoveText("€")]));
        await known.ChangeAsync(content => With(content, "name", new SavedSteps("shared")));
        var list = Known.List(known.Tag, name: i => $"Säge {i} €");
        var here = await FilesAsync(app, known.Person, known.Profile, list);
        var file = await app.BytesAsync(await app.BackUpAsync(person));

        await WithOtherAsync(async (other, manager) =>
        {
            await other.RestoreAsync(manager, file);
            Assert.Equal(Backups.Text(Backups.Read(file)), Backups.Text(await other.ContentAsync(manager)));
            var profile = await other.WithDbAsync(db => db.Profiles.AsNoTracking().SingleAsync(x => x.Name == known.Name));
            var versions = await other.WithDbAsync(db => db.Versions.AsNoTracking().Where(x => x.ProfileId == profile.Id).OrderBy(x => x.Number).ToListAsync());
            Assert.Equal(Enumerable.Range(5, Limits.VersionsInABackup), versions.Select(version => version.Number));
            Assert.Equal(versions[^1].Id, profile.CurrentVersionId);
            Assert.All(versions, version => Assert.Equal(("", (long?)null), (version.AuthorName, version.AccountId)));

            var there = await FilesAsync(other, manager, profile.Id, list);
            Assert.Equal(here.Select(one => one.Name), there.Select(one => one.Name));
            Assert.All(here.Zip(there), pair => Assert.Equal(pair.First.Content, pair.Second.Content));
        });
    }

    [DbFact]
    public async Task Restoring_twice_changes_nothing_and_the_same_backup_has_nothing_to_do_here()
    {
        var person = await app.ManagerAsync();
        var known = await Known.BeginAsync(app);
        var file = await app.BytesAsync(await app.BackUpAsync(person));
        var version = await known.VersionAsync();
        Assert.Equal(new RestoreDone(0, 0), await app.RestoreAsync(person, file));
        await WithOtherAsync(async (other, manager) =>
        {
            Assert.NotEqual(new RestoreDone(0, 0), await other.RestoreAsync(manager, file));
            var after = Backups.Text(await other.ContentAsync(manager));
            Assert.Equal(new RestoreDone(0, 0), await other.RestoreAsync(manager, file));
            Assert.Equal(after, Backups.Text(await other.ContentAsync(manager)));
            Assert.Single(await other.LogAsync(), line => line.Action == LogAction.BackupRestored);
        });
        Assert.Equal(version, await known.VersionAsync());
    }

    [DbFact]
    public async Task What_is_only_here_stays_and_what_differs_becomes_as_in_the_backup()
    {
        var person = await app.ManagerAsync();
        var (changed, only) = (await Known.BeginAsync(app), 0L);
        var before = await app.ContentAsync(person);
        var file = Backups.Write(before);
        await app.WithDbAsync(async db =>
        {
            var target = await db.Targets.SingleAsync(x => x.Key == changed.Target);
            (target.Name, target.NameKey) = ("Changed " + changed.Tag, NameKey.Of("Changed " + changed.Tag));
            target.Fields = new FieldList([.. target.Fields.Rows, new FieldRow(new TargetField("mine", "Only here", "mine", FieldType.Text), FieldGroup.Article)]);
            target.Words = new WordList([new WordRow("typed", new WordEntry("Only here", "mine")), .. target.Words.Rows]);
            return await db.SaveChangesAsync();
        });
        only = (await Known.BeginAsync(app)).Profile;
        await changed.ChangeAsync(content => content with { AlwaysAsk = true });

        var source = new RestoreSource(null, await app.SendAsync(person, file));
        var view = await app.RestoreAsync(restore => restore.LookAsync(person, source));
        var counts = view.Areas.ToDictionary(count => count.Area);
        Assert.Equal((0, 1), (counts[RestoreArea.Profiles].New, counts[RestoreArea.Profiles].Changed));
        Assert.True(counts[RestoreArea.Profiles].OnlyHere >= 1);
        Assert.Equal((0, 1), (counts[RestoreArea.Targets].New, counts[RestoreArea.Targets].Changed));
        Assert.True(counts[RestoreArea.Words].OnlyHere >= 1);
        await app.RestoreAsync(restore => restore.RestoreAsync(person, source, RestorePlan.AllAreas, view.Seen));

        var after = await app.ContentAsync(person);
        var target = after.Targets.Single(one => one.Key == changed.Target);
        Assert.Equal(before.Targets.Single(one => one.Key == changed.Target).Name, target.Name);
        Assert.Equal("mine", target.Fields.Rows[^1].Field.Id); // still behind the same one
        Assert.Equal("Only here", target.Words.Rows[0].Word!.Word);
        Assert.True(await app.WithDbAsync(db => db.Profiles.AnyAsync(x => x.Id == only)));
        var newest = (await changed.VersionsAsync(versions => versions.ListAsync(person, changed.Profile, 1))).Lines.Rows[0];
        Assert.Equal((3, person.Name), (newest.Number, newest.AuthorName));
        Assert.StartsWith("Aus der Sicherung vom ", newest.Title.Text("de"), StringComparison.Ordinal);
        Assert.False(after.Profiles.Single(one => one.Name == changed.Name).Content.AlwaysAsk);
    }

    /// <summary>Which list has taught a word is known here only. A number in a file could be the one of quite another list.</summary>
    [DbFact]
    public async Task A_learned_word_travels_without_its_list_and_keeps_it_where_it_is_the_same()
    {
        var person = await app.ManagerAsync();
        var known = await Known.BeginAsync(app);
        var second = await known.SendAsync(Known.List(known.Tag, heading: "price net"));
        await known.AnswerAsync(second.Id, new TypedAnswer("price", AnswerKind.Always, "price net"));
        await app.WorkAsync("files");
        Assert.Equal(second.Id, await TaughtByAsync(app));

        var content = await app.ContentAsync(person);
        var saved = content.Targets.Single(target => target.Key == known.Target);
        Assert.All(saved.Words.Rows, row => Assert.Null(row.Delivery));
        Assert.DoesNotContain("Delivery", Backups.Text(content), StringComparison.Ordinal);
        await app.RestoreAsync(person, Backups.Write(Only(content, saved with { Name = "Other " + known.Tag, Words = Numbered(saved.Words) })));
        Assert.Equal(second.Id, await TaughtByAsync(app)); // the word is as it was, so it can still be taken back

        await WithOtherAsync(async (other, manager) =>
        {
            await other.RestoreAsync(manager, Backups.Write(Only(content, saved with { Words = Numbered(saved.Words) })));
            Assert.Null(await TaughtByAsync(other));
        });

        Task<long?> TaughtByAsync(TestApp where) => where.WithDbAsync(async db => (await db.Targets.AsNoTracking().SingleAsync(x => x.Key == known.Target)).Words.Rows.Single(row => row.Word?.Word == "price net").Delivery);

        static WordList Numbered(WordList words) => new([.. words.Rows.Select(row => row with { Delivery = 4711 })]);

        BackupContent Only(BackupContent all, BackupTarget target) => new(BackupKind.Backup, all.Created, [target], [.. all.Rules.Where(rule => rule.Target == target.Key)], []);
    }

    [DbFact]
    public async Task The_next_list_after_a_restore_waits_and_the_one_after_it_goes_out_again()
    {
        var person = await app.ManagerAsync();
        var known = await Known.BeginAsync(app);
        Assert.Equal(DeliveryState.Done, (await known.SendAsync()).State); // by itself
        var file = await app.BytesAsync(await app.BackUpAsync(person));
        await known.ChangeAsync(content => With(content, "name", new PutInFront("X")));
        await known.PutOutAsync((await known.SendAsync(name: "mit x.csv")).Id);
        Assert.Equal(DeliveryState.Done, (await known.SendAsync(name: "wieder.csv")).State); // the last list has been made with version 2

        await app.RestoreAsync(person, file);
        Assert.Equal(3, await known.VersionAsync());
        var next = await known.SendAsync(name: "danach.csv");
        Assert.Equal((DeliveryState.Check, true), (next.State, (await known.ReasonsAsync(next.Id)).Length > 0));
        Assert.False((await known.RunAsync(next.Id)).ByItself);
        await known.PutOutAsync(next.Id);
        Assert.Equal(DeliveryState.Done, (await known.SendAsync(name: "später.csv")).State);
    }

    /// <summary>The profile keeps its version, but what comes out of it is another thing.</summary>
    [DbTheory]
    [InlineData(RestoreArea.Rules)]
    [InlineData(RestoreArea.Outputs)]
    [InlineData(RestoreArea.Targets)]
    public async Task The_next_list_waits_as_well_when_only_something_around_the_profile_was_restored(RestoreArea area)
    {
        var person = await app.ManagerAsync();
        var known = await Known.BeginAsync(app);
        await RuleAsync(app, "r" + known.Tag, RuleStage.Field, new RuleContent([new PutInFront("A")]));
        await known.ChangeAsync(content => With(content, "name", new SavedSteps("r" + known.Tag)));
        await known.PutOutAsync((await known.SendAsync()).Id);
        var file = await app.BytesAsync(await app.BackUpAsync(person));
        await app.WithDbAsync(async db =>
        {
            (await db.Rules.SingleAsync(x => x.Key == "r" + known.Tag)).Content = new RuleContent([new PutInFront("B")]);
            var target = await db.Targets.SingleAsync(x => x.Key == known.Target);
            target.Fields = new FieldList([.. target.Fields.Rows.Select(row => row.Field.Id == "name" ? row with { Field = row.Field with { Required = true } } : row)]);
            var output = await db.Outputs.SingleAsync(x => x.TargetId == target.Id);
            output.Content = output.Content with { Format = new CsvFormat { Delimiter = "\t" } };
            return await db.SaveChangesAsync();
        });
        await known.PutOutAsync((await known.SendAsync(name: "anders.csv")).Id);
        Assert.Equal(DeliveryState.Done, (await known.SendAsync(name: "wieder.csv")).State);

        await app.RestoreAsync(person, file, area);
        Assert.Equal(2, await known.VersionAsync());
        var next = await known.SendAsync(name: "danach.csv");
        Assert.Equal(DeliveryState.Check, next.State);
    }

    [DbFact]
    public async Task The_first_list_of_a_profile_that_came_with_a_backup_waits_for_a_person()
    {
        var person = await app.ManagerAsync();
        var known = await Known.BeginAsync(app);
        var file = await app.BytesAsync(await app.BackUpAsync(person));
        await WithOtherAsync(async (other, manager) =>
        {
            await other.RestoreAsync(manager, file);
            var first = await other.ReadAsync(manager, "liste.csv", Encoding.UTF8.GetBytes(Known.List(known.Tag)));
            Assert.Equal((DeliveryState.Check, true), (first.State, first.ProfileId is not null)); // recognised, and nothing more
            var there = known with { App = other, Person = manager, Profile = first.ProfileId!.Value, First = first.Id };
            await there.PutOutAsync(first.Id);
            Assert.Equal(DeliveryState.Done, (await there.SendAsync(name: "zweite.csv")).State);
        });
    }

    [DbFact]
    public async Task Lists_that_wait_are_calculated_anew_and_an_open_draft_hears_of_the_new_version()
    {
        var person = await app.ManagerAsync();
        var known = await Known.BeginAsync(app);
        var file = await app.BytesAsync(await app.BackUpAsync(person));
        await known.ChangeAsync(content => With(content, "name", new PutInFront("X")));
        var waits = (await known.SendAsync()).Id;
        var draft = await app.ReopenAsync(known.Person, waits);
        var fresh = await app.BeginAsync(known.Person, known.Target, "Pellin " + known.Tag); // for a supplier who is not in the backup
        Assert.Equal(2, (await known.RunAsync(waits)).VersionNumber);

        await app.RestoreAsync(person, file);
        await app.WorkAsync("files");
        var run = await known.RunAsync(waits);
        Assert.Equal((3, DeliveryState.Check), (run.VersionNumber, (await app.DeliveryAsync(waits)).State));
        Assert.DoesNotContain("X", string.Join("", run.Input.Profile.Fields.SelectMany(field => field.Steps).OfType<PutInFront>().Select(step => step.Text)), StringComparison.Ordinal);
        await Assert.ThrowsAsync<ConflictException>(() => app.SaveAsync(known.Person, draft, putOut: false));
        Assert.True(await app.WithDbAsync(db => db.Drafts.AnyAsync(x => x.Id == fresh)));
    }

    [DbFact]
    public async Task A_name_that_is_taken_by_something_else_gets_a_number_and_goes_on_having_it()
    {
        var person = await app.ManagerAsync();
        var known = await Known.BeginAsync(app);
        var content = await app.ContentAsync(person);
        var file = Backups.Write(new BackupContent(BackupKind.Backup, content.Created, [content.Targets.Single(one => one.Key == known.Target)], [], [content.Profiles.Single(one => one.Name == known.Name)]));
        await WithOtherAsync(async (other, manager) =>
        {
            await other.PutOutAsync(manager, await other.TargetAsync(new CsvFormat()), known.Name.ToUpperInvariant(), Known.List(known.Tag));
            await other.RestoreAsync(manager, file);
            var names = await other.WithDbAsync(db => db.Profiles.OrderBy(x => x.Id).Select(x => x.Name).ToListAsync());
            Assert.Equal([known.Name.ToUpperInvariant(), known.Name + " (2)"], names);
            Assert.Equal(new RestoreDone(0, 0), await other.RestoreAsync(manager, file)); // it is known by its key, so there is no third one
        });
    }

    [DbFact]
    public async Task Two_installations_with_the_sample_have_two_targets_afterwards_or_one_when_it_is_the_same()
    {
        var person = await app.ManagerAsync();
        await app.WithAsync(sp => sp.GetRequiredService<SampleMaker>().MakeMissingAsync());
        var content = await app.ContentAsync(person);
        var sample = content.Targets.Single(target => target.Words.Find("word-ek") is not null);
        var file = Backups.Write(new BackupContent(BackupKind.Backup, content.Created, [sample], [.. content.Rules.Where(rule => rule.Target is null || rule.Target == sample.Key)], []));
        await WithOtherAsync(async (other, manager) =>
        {
            await other.WithAsync(sp => sp.GetRequiredService<SampleMaker>().MakeMissingAsync());
            var own = await other.ContentAsync(manager);
            await other.RestoreAsync(manager, file);
            var after = await other.ContentAsync(manager);
            Assert.Equal(after.Targets.Count, after.Targets.Select(target => target.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.All(own.Targets, target => Assert.Contains(after.Targets, one => one.Key == target.Key));
            Assert.Equal(own.Targets[0].Key == sample.Key ? 1 : 2, after.Targets.Count);
            Assert.Equal(new RestoreDone(0, 0), await other.RestoreAsync(manager, file));
        });
    }

    [DbFact]
    public async Task An_area_that_lacks_what_it_needs_is_refused_by_name()
    {
        var person = await app.ManagerAsync();
        var known = await Known.BeginAsync(app);
        await RuleAsync(app, "n" + known.Tag, RuleStage.Field, new RuleContent([new TidySpaces()]));
        await known.ChangeAsync(content => With(content, "name", new SavedSteps("n" + known.Tag)));
        var content = await app.ContentAsync(person);
        var file = Backups.Write(content with { Targets = [content.Targets.Single(one => one.Key == known.Target)], Rules = [content.Rules.Single(one => one.Key == "n" + known.Tag)], Profiles = [content.Profiles.Single(one => one.Name == known.Name)] });
        await WithOtherAsync(async (other, manager) =>
        {
            var before = Backups.Text(await other.ContentAsync(manager));
            await RefusedAsync("Rule.RestoreNeeds.Targets", RestoreArea.Profiles);
            await RefusedAsync("Rule.RestoreNeeds.Targets", RestoreArea.Outputs);
            await RefusedAsync("Rule.RestoreNeeds.Outputs", RestoreArea.Profiles, RestoreArea.Targets);
            await RefusedAsync("Rule.RestoreNeeds.Rules", RestoreArea.Profiles, RestoreArea.Targets, RestoreArea.Outputs);
            await Assert.ThrowsAsync<RuleException>(() => other.RestoreAsync(restore => restore.RestoreAsync(manager, new RestoreSource(null, ""), new HashSet<RestoreArea>(), "")));
            Assert.Equal(before, Backups.Text(await other.ContentAsync(manager)));
            await other.RestoreAsync(manager, file, RestoreArea.Targets, RestoreArea.Outputs, RestoreArea.Rules);
            Assert.Equal(new RestoreDone(1, 0), await other.RestoreAsync(manager, file, RestoreArea.Profiles)); // now everything is there

            async Task RefusedAsync(string key, params RestoreArea[] areas) => Assert.Equal(key, (await Assert.ThrowsAsync<RuleException>(() => other.RestoreAsync(manager, file, areas))).Key);
        });
    }

    [DbFact]
    public async Task One_profile_as_a_file_brings_all_it_needs()
    {
        var known = await Known.BeginAsync(app);
        var (supplier, file) = await app.BackupsAsync(backups => backups.ProfileAsync(known.Person, known.Profile));
        Assert.Equal(known.Name, supplier);
        await WithOtherAsync(async (other, manager) =>
        {
            await other.RestoreAsync(manager, file);
            var there = await FilesAsync(other, manager, await other.WithDbAsync(db => db.Profiles.Select(x => x.Id).SingleAsync()), Known.List(known.Tag));
            Assert.Equal(await known.TextAsync(known.First), Encoding.UTF8.GetString(there[0].Content).TrimStart('\ufeff'));
        });
        var viewer = await app.AddPersonAsync("Looks" + known.Tag, AppRole.Checker);
        await Assert.ThrowsAsync<ForbiddenException>(() => app.BackupsAsync(backups => backups.ProfileAsync(viewer, known.Profile)));
    }

    private static ProfileContent With(ProfileContent content, string field, Step step) => RestoreSafetyTests.With(content, field, step);

    private static Task RuleAsync(TestApp app, string key, RuleStage stage, RuleContent content) => app.WithDbAsync(async db =>
    {
        db.Rules.Add(new SavedRule { Key = key, Name = "Rule " + key, NameKey = NameKey.Of("Rule " + key), Stage = stage, Content = content });
        return await db.SaveChangesAsync();
    });

    /// <summary>Puts a list out with a profile and gets all of its files.</summary>
    private static async Task<List<(string Name, byte[] Content)>> FilesAsync(TestApp app, Person person, long profile, string list)
    {
        var known = new Known(app, person, profile, 0, "", "", "");
        var delivery = await app.CalculateAsync(person, profile, "vergleich.csv", list);
        await known.PutOutAsync(delivery);
        var files = new List<(string, byte[])>();
        foreach (var file in (await app.ResultAsync(person, delivery)).Files)
        {
            files.Add((file.FileName, await app.DownloadAsync(person, delivery, file)));
        }

        Assert.NotEmpty(files);
        return files;
    }

    private async Task WithOtherAsync(Func<TestApp, Person, Task> work)
    {
        var other = new TestApp(databases);
        await other.InitializeAsync();
        try
        {
            await work(other, await other.ManagerAsync());
        }
        finally
        {
            await other.DisposeAsync();
        }
    }
}
