using System.Globalization;
using System.Text;
using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Common;
using MatTransform.Core.Jobs;
using MatTransform.Core.Log;
using MatTransform.Core.Rights;
using MatTransform.Core.Settings;
using MatTransform.Infrastructure.Backup;
using MatTransform.Infrastructure.Files;
using MatTransform.Infrastructure.Jobs;
using MatTransform.Tests.Support;
using MatUi.Razor;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Backup;

/// <summary>Making backups, by hand and at night, and what is said when that fails.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class BackupTests(TestApp app) : IClassFixture<TestApp>
{
    [DbFact]
    public async Task A_backup_holds_what_was_set_up_and_nobody_and_nothing_secret()
    {
        var person = await app.ManagerAsync();
        await app.ConnectMailAsync();
        var known = await Known.BeginAsync(app);
        var name = await app.BackUpAsync(person);
        var text = Encoding.UTF8.GetString(await app.BytesAsync(name));
        Assert.Contains(known.Name, text, StringComparison.Ordinal);
        Assert.Contains(known.Target, text, StringComparison.Ordinal);
        foreach (var secret in new[] { person.Name, known.Person.Name, "@example.com", "example.com", "Post", "F-10001", (await app.DeliveryAsync(known.First)).FileName, TestApp.Password })
        {
            Assert.DoesNotContain(secret, text, StringComparison.OrdinalIgnoreCase);
        }

        var line = app.BackupFiles().Single(one => one.Name == name);
        Assert.Equal((BackupOccasion.Manual, (long)Encoding.UTF8.GetByteCount(text)), (line.Occasion, line.Size));
        Assert.Contains((await app.LogAsync()), entry => entry.Action == LogAction.BackupMade && entry.Values[0] == name && entry.ActorName == person.Name);
        await app.BackupsAsync(backups => backups.DeleteAsync(person, name));
        Assert.DoesNotContain(app.BackupFiles(), one => one.Name == name);
        await Assert.ThrowsAsync<NotFoundException>(() => app.BackupsAsync(backups => backups.DeleteAsync(person, name)));
    }

    [DbFact]
    public async Task Every_night_there_is_one_also_when_the_app_was_off_at_that_hour()
    {
        await app.CareAsync();
        await app.CareAsync();
        var next = Assert.Single(await PlannedAsync()).RunAt;
        Assert.Equal(new TimeSpan(BackupHandler.Hour, 0, 0), UiDates.Local(next).TimeOfDay);
        Assert.InRange(next - app.Clock.GetUtcNow().UtcDateTime, TimeSpan.Zero, TimeSpan.FromHours(25));

        var before = Nightly();
        await app.WorkAsync(BackupHandler.Name);
        Assert.Empty(Nightly().Except(before)); // not before its time

        app.Clock.Move(next - app.Clock.GetUtcNow().UtcDateTime + TimeSpan.FromHours(6)); // nobody was there at three
        await app.WorkAsync(BackupHandler.Name);
        Assert.Single(Nightly().Except(before)); // an old one may have gone
        var after = Assert.Single(await PlannedAsync()).RunAt;
        Assert.Equal((new TimeSpan(BackupHandler.Hour, 0, 0), DateOnly.FromDateTime(UiDates.Local(next)).AddDays(1)), (UiDates.Local(after).TimeOfDay, DateOnly.FromDateTime(UiDates.Local(after))));
    }

    [DbFact]
    public async Task Old_ones_go_and_the_ones_made_by_hand_and_the_last_three_stay()
    {
        var person = await app.ManagerAsync();
        var folder = Directory.CreateDirectory(Path.Combine(app.DataFolder, "backups")).FullName;
        foreach (var file in Directory.EnumerateFiles(folder))
        {
            File.Delete(file);
        }

        Put(29, "nightly");
        Put(31, "nightly");
        Put(40, "before");
        Put(400, "manual");
        await File.WriteAllTextAsync(Path.Combine(folder, "notes.txt"), "of somebody else");
        await app.BackUpAsync(person); // one by hand does not count among the three
        Assert.Equal(5, app.BackupFiles().Count); // three made by themselves, however old

        Put(1, "nightly");
        await app.BackUpAsync(person);
        Assert.Equal([1, 29, 31, 400], Ages()); // the one of 40 days is the fourth
        Put(2, "nightly");
        Put(3, "nightly");
        await app.BackUpAsync(person);
        Assert.Equal([1, 2, 3, 29, 400], Ages());
        Assert.True(File.Exists(Path.Combine(folder, "notes.txt")));

        void Put(int days, string occasion) => File.WriteAllText(Path.Combine(folder, $"mattransform-{UiDates.Local(app.Clock.GetUtcNow().UtcDateTime).AddDays(-days).ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}-{occasion}.json"), "{}");

        IEnumerable<int> Ages() => app.BackupFiles().Select(line => (int)Math.Round((UiDates.Local(app.Clock.GetUtcNow().UtcDateTime) - line.At).TotalDays)).Where(days => days > 0).Order();
    }

    /// <summary>Only the name says when a backup was made. Two in one second would be in any order, and the older one could be taken for the newest.</summary>
    [DbFact]
    public async Task Backups_of_the_same_second_stand_in_the_order_in_which_they_were_made()
    {
        var person = await app.ManagerAsync();
        var made = new List<string>();
        for (var i = 0; i < 6; i++)
        {
            made.Insert(0, await app.BackUpAsync(person));
        }

        var listed = app.BackupFiles().Where(line => made.Contains(line.Name)).ToList();
        Assert.Equal(made, listed.Select(line => line.Name));
        Assert.Equal(6, listed.Select(line => line.At).Distinct().Count());
    }

    [DbFact]
    public async Task A_night_without_a_backup_is_said_to_everybody_who_can_do_something()
    {
        var person = await app.ManagerAsync();
        await app.ConnectMailAsync();
        await app.CareAsync();
        app.Clock.Move(TimeSpan.FromDays(1));
        await app.WorkAsync(BackupHandler.Name); // the night before went well, whatever the other tests have left behind
        app.Clock.Move(TimeSpan.FromDays(1));
        var (files, mails) = (app.BackupFiles().Count, app.Mail.All.Count);
        await WhileFullAsync(async () =>
        {
            await app.WorkAsync(BackupHandler.Name);
            Assert.Equal("Der Speicher ist voll. Lösche alte Sicherungen oder Lieferungen.", (await WorryAsync(person))?.Text);
            for (var hours = 1; hours < 4; hours++) // three more tries, one every hour
            {
                Assert.InRange(Assert.Single(await PlannedAsync()).RunAt - app.Clock.GetUtcNow().UtcDateTime, TimeSpan.FromMinutes(59), TimeSpan.FromHours(1));
                app.Clock.Move(TimeSpan.FromMinutes(61));
                await app.WorkAsync(BackupHandler.Name);
            }
        });
        Assert.Equal(files, app.BackupFiles().Count);
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(app.DataFolder, "tmp"))); // no half one is left
        Assert.Single(await app.LogAsync(), line => line.Action == LogAction.BackupFailed && line.ActorName is null);
        Assert.Equal(new TimeSpan(BackupHandler.Hour, 0, 0), UiDates.Local(Assert.Single(await PlannedAsync()).RunAt).TimeOfDay); // from now on every night again

        await app.WorkAsync();
        var managers = (await app.WithDbAsync(db => db.Accounts.AsNoTracking().ToListAsync())).Count(account => account.Role.Has(Right.Manage));
        Assert.Equal(managers, app.Mail.All.Skip(mails).Count(mail => mail.Subject.Contains("Sicherung", StringComparison.Ordinal)));

        await app.BackUpAsync(person);
        Assert.Null(await WorryAsync(person)); // the last one counts
    }

    [DbFact]
    public async Task A_disk_that_is_full_and_a_folder_that_cannot_be_written_are_named()
    {
        var person = await app.ManagerAsync();
        await WhileFullAsync(async () => Assert.Equal("Der Speicher ist voll. Lösche alte Sicherungen oder Lieferungen.", (await RefusedAsync()).Values[0]));
        var folder = Path.Combine(app.DataFolder, "backups");
        var aside = folder + "-aside";
        Directory.CreateDirectory(folder);
        Directory.Move(folder, aside);
        try
        {
            await File.WriteAllTextAsync(folder, "a file in its place");
            Assert.Equal("Der Ordner für Sicherungen lässt sich nicht beschreiben. Prüf den Datenordner.", (await RefusedAsync()).Values[0]);
            Assert.NotNull(await WorryAsync(person));
        }
        finally
        {
            File.Delete(folder);
            Directory.Move(aside, folder);
        }

        async Task<RuleException> RefusedAsync() => await Assert.ThrowsAsync<RuleException>(() => app.BackupsAsync(backups => backups.MakeAsync(person)));
    }

    [DbFact]
    public async Task A_program_that_dies_while_it_makes_one_leaves_no_half_one_and_the_next_makes_it_up()
    {
        await app.CareAsync();
        app.Clock.Move(TimeSpan.FromDays(1));
        var before = Nightly();
        await File.WriteAllTextAsync(Path.Combine(app.DataFolder, "tmp", "half.one"), "{\"app\":\"MatTransform\"");
        var due = app.Clock.GetUtcNow().UtcDateTime;
        await app.WithDbAsync(db => db.Jobs.Where(x => x.Kind == BackupHandler.Name && x.State == JobState.Waiting).ExecuteUpdateAsync(set => set
            .SetProperty(x => x.State, JobState.Running).SetProperty(x => x.Attempt, 1).SetProperty(x => x.LockedUntil, due.AddMinutes(2))));
        await app.WorkAsync(BackupHandler.Name);
        Assert.Empty(Nightly().Except(before));

        app.Clock.Move(TimeSpan.FromMinutes(3)); // nobody has held on to it
        await app.WorkAsync(BackupHandler.Name);
        Assert.Single(Nightly().Except(before)); // an old one may have gone
        await app.CareAsync();
        Assert.Single(await PlannedAsync());
    }

    [DbFact]
    public async Task Only_who_manages_may_do_any_of_this()
    {
        var editor = await app.AddPersonAsync("Edits", AppRole.Editor);
        await Assert.ThrowsAsync<ForbiddenException>(() => app.BackupsAsync(backups => backups.MakeAsync(editor)));
        await Assert.ThrowsAsync<ForbiddenException>(() => app.BackupsAsync(backups => backups.ViewAsync(editor)));
        await Assert.ThrowsAsync<ForbiddenException>(() => app.BackupsAsync(backups => backups.DeleteAsync(editor, "x")));
        await Assert.ThrowsAsync<ForbiddenException>(() => app.BackupsAsync(backups => backups.SaveKeepAsync(editor, 10, isSure: false)));
        await Assert.ThrowsAsync<ForbiddenException>(() => app.SendAsync(editor, [1]));

        var gone = await app.ManagerAsync();
        var name = await app.BackUpAsync(gone);
        await app.WithDbAsync(db => db.Accounts.Where(x => x.Id == gone.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.Role, AppRole.Editor))); // since the page was sent
        await Assert.ThrowsAsync<ForbiddenException>(() => app.BackupsAsync(backups => backups.DeleteAsync(gone, name)));
        await Assert.ThrowsAsync<ForbiddenException>(() => app.BackupsAsync(backups => backups.SaveKeepAsync(gone, 10, isSure: false)));
    }

    [DbTheory]
    [InlineData("../outside.json")]
    [InlineData("mattransform-20270101-030000-nightly.json/../../outside.json")]
    [InlineData("mattransform-20270101-030000-nightly.json")]
    [InlineData("")]
    public async Task No_name_leads_out_of_the_folder(string name)
    {
        var person = await app.ManagerAsync();
        var outside = Path.Combine(app.DataFolder, "outside.json");
        await File.WriteAllTextAsync(outside, "{}");
        await app.BackUpAsync(person); // now the folder exists
        await Assert.ThrowsAsync<NotFoundException>(() => app.BackupsAsync(backups =>
        {
            backups.Open(person, name).Dispose();
            return Task.CompletedTask;
        }));
        await Assert.ThrowsAsync<NotFoundException>(() => app.BackupsAsync(backups => backups.DeleteAsync(person, name)));
        Assert.True(File.Exists(outside));
    }

    [DbFact]
    public async Task How_many_deliveries_stay_is_one_of_the_choices()
    {
        var person = await app.ManagerAsync();
        Assert.Equal(50, (await app.BackupsAsync(backups => backups.ViewAsync(person))).KeepDeliveries);
        await Assert.ThrowsAsync<RuleException>(() => app.BackupsAsync(backups => backups.SaveKeepAsync(person, 7, isSure: false)));
        await app.BackupsAsync(backups => backups.SaveKeepAsync(person, 0, isSure: false));
        await app.BackupsAsync(backups => backups.SaveKeepAsync(person, 0, isSure: false));
        Assert.Equal(0, (await app.ContentAsync(person)).Settings!.KeepDeliveries);
        Assert.Single(await app.LogAsync(), line => line.Action == LogAction.KeepChanged);
        await app.BackupsAsync(backups => backups.SaveKeepAsync(person, Setting.KeepChoices[1], isSure: false));
    }

    private IReadOnlyList<string> Nightly() => [.. app.BackupFiles().Where(line => line.Occasion == BackupOccasion.Nightly).Select(line => line.Name)];

    private Task<BackupWorry?> WorryAsync(Person person) => app.BackupsAsync(backups => backups.WorryAsync(person));

    private Task<List<Job>> PlannedAsync() => app.WithDbAsync(db => db.Jobs.AsNoTracking().Where(x => x.Kind == BackupHandler.Name && x.State == JobState.Waiting).ToListAsync());

    private Task WhileFullAsync(Func<Task> work) => app.WithAsync(async sp =>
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
}
