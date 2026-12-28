using System.Globalization;
using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Backup;
using MatTransform.Core.Documents;
using MatTransform.Core.Jobs;
using MatTransform.Core.Log;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Writing;
using MatTransform.Infrastructure.Backup;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Files;
using MatTransform.Infrastructure.Settings;
using MatTransform.Tests.Support;
using MatUi.Razor;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Backup;

/// <summary>Backups that cannot be made as usual: what is saved all the same, and that somebody hears of it.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class BackupWorryTests(TestDatabases databases)
{
    [DbFact]
    public Task A_damaged_profile_does_not_cost_the_others_their_backup() => WithAppAsync(async (app, person) =>
    {
        var (damaged, good) = (await Known.BeginAsync(app), await Known.BeginAsync(app));
        var number = await damaged.VersionAsync();
        await NumberAsync(int.MaxValue); // after it there is no next one
        var content = await app.ContentAsync(person);
        Assert.Equal([good.Name], content.Profiles.Select(profile => profile.Name));
        var worry = await WorryAsync(app, person);
        Assert.Equal((BackupWorryKind.Without, damaged.Name, true), (worry!.Kind, worry.Text, worry.IsUrgent));
        await NumberAsync(number);
        Assert.Equal(2, (await app.ContentAsync(person)).Profiles.Count);
        Assert.Null(await WorryAsync(app, person));

        Task NumberAsync(int now) => app.WithDbAsync(db => db.Versions.Where(x => x.ProfileId == damaged.Profile).ExecuteUpdateAsync(set => set.SetProperty(x => x.Number, now)));
    });

    /// <summary>What is written has to be readable. Otherwise the way back would lead to a file that nobody takes.</summary>
    [DbFact]
    public Task A_backup_that_cannot_be_read_again_is_none() => WithAppAsync(async (app, person) =>
    {
        var target = await app.TargetAsync(new CsvFormat());
        await app.WithDbAsync(async db =>
        {
            (await db.Targets.SingleAsync(x => x.Key == target)).Words = new WordList([new WordRow("w", new WordEntry("EK", "../price"))]); // no page could have made that
            return await db.SaveChangesAsync();
        });
        Assert.Equal("Rule.BackupFailed", (await Assert.ThrowsAsync<RuleException>(() => app.BackupsAsync(backups => backups.MakeAsync(person)))).Key);
        Assert.Empty(app.BackupFiles());
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(app.DataFolder, "tmp")));
        Assert.Equal((BackupWorryKind.Failed, BackupTrouble.Unreadable.ToString()), ((await WorryAsync(app, person))!.Kind, (await app.LogAsync())[^1].Values[0]));
    });

    [DbFact]
    public Task When_it_becomes_too_large_older_versions_stay_out_and_the_current_one_never() => WithAppAsync(async (app, person) =>
    {
        var known = await Known.BeginAsync(app);
        for (var i = 0; i < 6; i++)
        {
            await known.ChangeAsync(content => content with { AlwaysAsk = i % 2 == 0 });
        }

        var most = 0L;
        foreach (var versions in new[] { 7, 5, 1 })
        {
            using (var scope = app.Scopes.CreateScope())
            {
                scope.ServiceProvider.GetRequiredService<BackupStore>().Most = most == 0 ? Limits.Backup : most;
            }

            var file = await app.BytesAsync(await app.BackUpAsync(person));
            var kept = Assert.Single(Backups.Read(file).Profiles).Versions.Select(version => version.Number);
            Assert.Equal(Enumerable.Range(8 - versions, versions), kept);
            Assert.Equal(most == 0 ? null : versions.ToString(CultureInfo.InvariantCulture), (await WorryAsync(app, person))?.Text);
            Assert.True(most == 0 || file.Length <= most);
            most = file.Length - 1;
        }

        using var last = app.Scopes.CreateScope();
        last.ServiceProvider.GetRequiredService<BackupStore>().Most = most;
        var refused = await Assert.ThrowsAsync<RuleException>(() => app.BackupsAsync(backups => backups.MakeAsync(person)));
        Assert.Equal("Sie wäre größer als 100 MB. Lösche Profile, die niemand mehr braucht.", refused.Values[0]);
    });

    /// <summary>Whatever ends the program writes nothing down, so the files say whether the nights are all right.</summary>
    [DbFact]
    public Task Two_days_without_a_backup_of_the_night_are_said() => WithAppAsync(async (app, person) =>
    {
        Assert.Null(await WorryAsync(app, person)); // on the first day there was no night yet
        app.Clock.Move(TimeSpan.FromHours(47));
        Assert.Null(await WorryAsync(app, person));
        app.Clock.Move(TimeSpan.FromHours(2));
        Assert.Equal((BackupWorryKind.Old, (DateTime?)null), ((await WorryAsync(app, person))!.Kind, (await WorryAsync(app, person))!.At));
        await app.BackUpAsync(person); // one by hand is no sign that the nights work again
        Assert.Equal(BackupWorryKind.Old, (await WorryAsync(app, person))!.Kind);

        await app.CareAsync();
        app.Clock.Move(TimeSpan.FromDays(1));
        await app.WorkAsync(BackupHandler.Name);
        var made = app.Clock.GetUtcNow().UtcDateTime;
        Assert.Null(await WorryAsync(app, person));
        app.Clock.Move(TimeSpan.FromHours(49));
        var worry = await WorryAsync(app, person);
        Assert.Equal((BackupWorryKind.Old, true), (worry!.Kind, worry.IsUrgent));
        Assert.InRange(made - worry.At!.Value, TimeSpan.FromSeconds(-1), TimeSpan.FromMinutes(1));
        using var browser = await app.BrowserAsync(person);
        Assert.Contains("gab es nachts keine Sicherung mehr. Starte MatTransform neu.", (await browser.GetAsync("/")).Text, StringComparison.Ordinal);
    });

    [DbFact]
    public Task A_folder_that_cannot_be_read_is_not_an_empty_one() => WithAppAsync(async (app, person) =>
    {
        await app.BackUpAsync(person);
        var folder = Path.Combine(app.DataFolder, "backups");
        Directory.Move(folder, folder + "-aside");
        await File.WriteAllTextAsync(folder, "a file in its place");
        Assert.Equal(BackupWorryKind.Folder, (await WorryAsync(app, person))!.Kind);
        using var browser = await app.BrowserAsync(person);
        var page = await browser.GetAsync("/settings/backup");
        Assert.Contains("Die Sicherungen lassen sich gerade nicht lesen.", page.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Noch keine Sicherung", page.Text, StringComparison.Ordinal);
        Assert.Contains("Die Sicherungen lassen sich gerade nicht lesen.", (await browser.GetAsync("/")).Text, StringComparison.Ordinal);
    });

    [DbFact]
    public Task A_backup_on_which_the_program_dies_twice_is_given_up_and_said() => WithAppAsync(async (app, person) =>
    {
        await app.CareAsync();
        app.Clock.Move(TimeSpan.FromDays(1));
        await RunningAsync(app, lost: 2);
        await app.WorkAsync(BackupHandler.Name);
        Assert.Empty(app.BackupFiles());
        Assert.Equal("MatTransform wurde dabei zweimal beendet. Prüf den Arbeitsspeicher.", (await WorryAsync(app, person))!.Text);
    });

    /// <summary>The program died once, and then the disk was full: the second try is the first that can say something.</summary>
    [DbFact]
    public Task The_first_failure_of_a_night_is_told_whichever_try_it_is() => WithAppAsync(async (app, person) =>
    {
        await app.CareAsync();
        app.Clock.Move(TimeSpan.FromDays(1));
        await RunningAsync(app, lost: 0);
        await WhileFullAsync(app, async () =>
        {
            for (var i = 0; i < 4; i++)
            {
                await app.WorkAsync(BackupHandler.Name);
                app.Clock.Move(TimeSpan.FromMinutes(61));
            }
        });
        Assert.Single(await app.LogAsync(), line => line.Action == LogAction.BackupFailed);
        Assert.Equal(BackupWorryKind.Failed, (await WorryAsync(app, person))!.Kind);
    });

    /// <summary>The housekeeper comes while a backup is being made. If it planned the next night at that moment, a failure could not come back in an hour.</summary>
    [DbFact]
    public Task The_housekeeper_takes_away_no_try() => WithAppAsync(async (app, _) =>
    {
        await app.CareAsync();
        app.Clock.Move(TimeSpan.FromDays(1));
        await RunningAsync(app, lost: 0);
        await app.CareAsync();
        await WhileFullAsync(app, () => app.WorkAsync(BackupHandler.Name));
        var next = await app.WithDbAsync(db => db.Jobs.AsNoTracking().SingleAsync(x => x.Kind == BackupHandler.Name));
        Assert.Equal(JobState.Waiting, next.State);
        Assert.InRange(next.RunAt - app.Clock.GetUtcNow().UtcDateTime, TimeSpan.FromMinutes(59), TimeSpan.FromHours(1));
    });

    /// <summary>A backup is one moment, whatever people change while it is written.</summary>
    [DbFact]
    public Task Everything_in_a_backup_is_of_the_same_moment() => WithAppAsync(async (app, person) =>
    {
        var known = await Known.BeginAsync(app);
        Task<string>? making = null;
        await app.WhileAsync($"""lock table "SupplierProfile" in access exclusive mode""", async waiting =>
        {
            making = app.BackUpAsync(person); // it has read the targets and waits for the profiles
            await waiting(1);
            var other = await app.TargetAsync(new CsvFormat());
            await app.WithDbAsync(async db =>
            {
                var version = await db.Versions.Where(x => x.ProfileId == known.Profile).OrderByDescending(x => x.Id).FirstAsync();
                version.Content = version.Content with { Target = other };
                return await db.SaveChangesAsync();
            });
        });
        var content = Backups.Read(await app.BytesAsync(await making!));
        Assert.Equal((known.Target, 1), (Assert.Single(content.Profiles).Content.Target, content.Targets.Count(target => target.Key == known.Target)));
        Assert.Null(await WorryAsync(app, person)); // and it did not leave the profile out either
    });

    /// <summary>In Athens the clocks jump from three to four, so in that night there is no three o'clock.</summary>
    [DbFact]
    public Task In_the_night_without_three_o_clock_it_is_the_first_moment_after_it() => WithAppAsync(async (app, _) =>
    {
        app.Clock.Move(new DateTime(2027, 3, 27, 20, 0, 0, DateTimeKind.Utc) - app.Clock.GetUtcNow().UtcDateTime);
        await app.WithAsync(async sp =>
        {
            var handler = ActivatorUtilities.CreateInstance<BackupHandler>(sp, sp.GetRequiredService<FixedSettings>() with { TimeZone = "Europe/Athens" });
            await handler.PlanAsync(CancellationToken.None);
        });
        Assert.Equal(new DateTime(2027, 3, 28, 1, 0, 0, DateTimeKind.Utc), await app.WithDbAsync(db => db.Jobs.Where(x => x.Kind == BackupHandler.Name).Select(x => x.RunAt).SingleAsync()));
    });

    private static Task<BackupWorry?> WorryAsync(TestApp app, Person person) => app.BackupsAsync(backups => backups.WorryAsync(person));

    /// <summary>The job that was planned began once, and nobody has held on to it since.</summary>
    private static Task RunningAsync(TestApp app, int lost) => app.WithDbAsync(db => db.Jobs.Where(x => x.Kind == BackupHandler.Name && x.State == JobState.Waiting).ExecuteUpdateAsync(set => set
        .SetProperty(x => x.State, JobState.Running).SetProperty(x => x.Attempt, 1).SetProperty(x => x.Lost, lost).SetProperty(x => x.LockedUntil, app.Clock.GetUtcNow().UtcDateTime.AddMinutes(-1))));

    private static Task WhileFullAsync(TestApp app, Func<Task> work) => app.WithAsync(async sp =>
    {
        var store = sp.GetRequiredService<FileStore>();
        var free = store.Free;
        store.Free = () => 0;
        try
        {
            await work();
        }
        finally
        {
            store.Free = free;
        }
    });

    /// <summary>Each test has an installation of its own: what is said depends on every backup there ever was.</summary>
    private async Task WithAppAsync(Func<TestApp, Person, Task> work)
    {
        var app = new TestApp(databases);
        await app.InitializeAsync();
        try
        {
            await work(app, await app.ManagerAsync());
        }
        finally
        {
            await app.DisposeAsync();
        }
    }
}
