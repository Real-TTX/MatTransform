using System.Text;
using MatTransform.Core.Accounts;
using MatTransform.Core.Backup;
using MatTransform.Core.Common;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Writing;
using MatTransform.Infrastructure.Backup;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Tests.Services.Backup;

/// <summary>
/// A restore may bring a mistake back that somebody has corrected. The lists then come out exactly like the last one that went out, so nothing else would notice. Every profile that does something
/// else after a restore waits for a person once.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class AskNextTests(TestApp app) : IClassFixture<TestApp>
{
    private const string Said = "Das Profil kam aus einer Sicherung. Sieh einmal drüber.";

    [DbFact]
    public async Task A_correction_that_no_list_has_used_yet_is_gone_and_the_next_list_waits()
    {
        var (person, known) = await KnownAsync();
        var file = await BackupAsync(person);
        await known.ChangeAsync(content => With(content, new PutInFront("Corrected ")));
        await app.RestoreAsync(person, file);

        var next = await known.SendAsync(name: "danach.csv");
        Assert.Equal((DeliveryState.Check, Said), (next.State, await WhyAsync(known, next.Id)));
        var other = await known.SendAsync(name: "noch eine.csv");
        Assert.Equal(DeliveryState.Check, other.State); // nobody has looked yet
        await known.PutOutAsync(next.Id);
        Assert.Null(await AskAsync(known));
        Assert.Equal(DeliveryState.Done, (await known.SendAsync(name: "später.csv")).State);
    }

    [DbFact]
    public async Task Always_ask_that_was_switched_on_after_the_backup_is_not_lost_without_a_word()
    {
        var (person, known) = await KnownAsync();
        var file = await BackupAsync(person);
        await known.ChangeAsync(content => content with { AlwaysAsk = true });
        await known.PutOutAsync((await known.SendAsync(name: "vorher.csv")).Id);
        await app.RestoreAsync(person, file);
        var next = await known.SendAsync(name: "danach.csv");
        Assert.Equal((DeliveryState.Check, Said), (next.State, await WhyAsync(known, next.Id)));
    }

    /// <summary>The profile itself has not changed, but what comes out of it has.</summary>
    [DbTheory]
    [InlineData(RestoreArea.Rules)]
    [InlineData(RestoreArea.Outputs)]
    [InlineData(RestoreArea.Targets)]
    public async Task What_changes_around_a_profile_counts_too(RestoreArea area)
    {
        var bystander = await Known.BeginAsync(app);
        var (person, known) = await KnownAsync();
        await app.WithDbAsync(async db =>
        {
            db.Rules.Add(new SavedRule { Key = "q" + known.Tag, Name = "Rule " + known.Tag, NameKey = NameKey.Of("Rule " + known.Tag), Stage = RuleStage.Field, Content = new RuleContent([new PutInFront("A")]) });
            return await db.SaveChangesAsync();
        });
        await known.ChangeAsync(content => With(content, new SavedSteps("q" + known.Tag)));
        await known.PutOutAsync((await known.SendAsync()).Id);
        var file = await BackupAsync(person);
        await app.WithDbAsync(async db =>
        {
            (await db.Rules.SingleAsync(x => x.Key == "q" + known.Tag)).Content = new RuleContent([new PutInFront("B")]);
            var target = await db.Targets.SingleAsync(x => x.Key == known.Target);
            target.Fields = new FieldList([.. target.Fields.Rows.Select(row => row.Field.Id == "name" ? row with { Field = row.Field with { Required = true } } : row)]);
            var output = await db.Outputs.SingleAsync(x => x.TargetId == target.Id);
            output.Content = output.Content with { Format = new CsvFormat { Delimiter = "\t" } };
            return await db.SaveChangesAsync();
        });

        await app.RestoreAsync(person, file, area);
        Assert.Equal((BackupKind.Backup, null), (await AskAsync(known), await AskAsync(bystander)));
        var next = await known.SendAsync(name: "danach.csv");
        Assert.Equal(DeliveryState.Check, next.State);
        Assert.Contains(Said, await WhyAsync(known, next.Id), StringComparison.Ordinal);
    }

    [DbFact]
    public async Task A_new_name_alone_is_no_reason_to_wait()
    {
        var (person, known) = await KnownAsync();
        var content = await app.ContentAsync(person);
        var file = Backups.Write(content with
        {
            Targets = [.. content.Targets.Select(target => target with { Description = "Newly described" })],
            Profiles = [.. content.Profiles.Select(profile => profile.Name == known.Name ? profile with { Description = "Newly described" } : profile)],
        });
        Assert.NotEqual(0, (await app.RestoreAsync(person, file)).Changed);
        Assert.Null(await AskAsync(known));
        Assert.Equal(DeliveryState.Done, (await known.SendAsync(name: "danach.csv")).State);
    }

    [DbFact]
    public async Task The_file_of_one_profile_is_called_a_file()
    {
        var (person, known) = await KnownAsync();
        var (_, file) = await app.BackupsAsync(backups => backups.ProfileAsync(person, known.Profile));
        await known.ChangeAsync(content => With(content, new PutInFront("Corrected ")));
        Assert.Equal(new RestoreDone(0, 1, known.Profile), await app.RestoreAsync(person, file));
        Assert.Equal("Das Profil kam aus einer Datei. Sieh einmal drüber.", await WhyAsync(known, (await known.SendAsync(name: "danach.csv")).Id));
    }

    /// <summary>It was judged before the restore and is stored after it. What it comes out as is right, but somebody has to have a look.</summary>
    [DbFact]
    public async Task A_list_that_is_calculated_while_somebody_restores_waits_too()
    {
        var (person, known) = await KnownAsync();
        await app.SendAsync(known.Person, ("jetzt.csv", Encoding.UTF8.GetBytes(Known.List(known.Tag))));
        await app.NextAsync();
        var delivery = await app.WithDbAsync(db => db.Deliveries.MaxAsync(x => x.Id));
        await app.BetweenAsync(delivery, () => app.WithDbAsync(db => db.Profiles.Where(x => x.Id == known.Profile).ExecuteUpdateAsync(set => set.SetProperty(x => x.AskNext, BackupKind.Backup))));
        await app.WorkAsync("files");
        Assert.Equal(DeliveryState.Check, (await app.DeliveryAsync(delivery)).State);
        Assert.NotNull(await AskAsync(known)); // it is still to be seen
    }

    /// <summary>Whoever puts a list out has seen what comes of it. A result of the version before says nothing about the one that holds now.</summary>
    [DbFact]
    public async Task Only_a_list_that_a_person_lets_go_with_this_version_answers_it()
    {
        var (person, known) = await KnownAsync();
        var file = await BackupAsync(person);
        await known.ChangeAsync(content => With(content, new PutInFront("Corrected ")));
        await app.RestoreAsync(person, file);
        var next = (await known.SendAsync(name: "danach.csv")).Id;
        var run = await known.RunAsync(next);
        await app.OrdersAsync(orders => orders.PutOutAsync(known.Person, next, run.Id, [.. run.Input.Outputs.Select(output => output.Key)]));
        await known.ChangeAsync(content => With(content, new PutInFront("Later "))); // while the files wait to be written
        await app.WorkAsync("files");
        Assert.NotNull(await AskAsync(known));
    }

    private async Task<(Person Person, Known Known)> KnownAsync()
    {
        var known = await Known.BeginAsync(app);
        Assert.Equal(DeliveryState.Done, (await known.SendAsync()).State); // it goes by itself
        return (await app.ManagerAsync(), known);
    }

    private async Task<byte[]> BackupAsync(Person person) => await app.BytesAsync(await app.BackUpAsync(person));

    private static ProfileContent With(ProfileContent content, Step step) => RestoreSafetyTests.With(content, "name", step);

    private static async Task<string> WhyAsync(Known known, long delivery) => string.Join(" | ", (await known.RunAsync(delivery)).Reasons.Select(reason => reason.Text("de")));

    private Task<BackupKind?> AskAsync(Known known) => app.WithDbAsync(db => db.Profiles.Where(x => x.Id == known.Profile).Select(x => x.AskNext).SingleAsync());
}
