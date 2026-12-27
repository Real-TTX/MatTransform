using MatTransform.Core;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Jobs;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Core.Rules;
using MatTransform.Engine.Rules;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Infrastructure.Files;
using MatTransform.Infrastructure.Jobs;
using MatTransform.Infrastructure.Profiles;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Deliveries;

/// <summary>What happens while a list that nobody looks at is on its way out: something changes, two come at once, the program dies.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class MeanwhileTests(TestApp app) : IClassFixture<TestApp>
{
    [DbFact]
    public async Task A_profile_that_is_changed_after_the_list_was_judged_stops_it()
    {
        var known = await Known.BeginAsync(app);
        var draft = (await app.OpenAsync(known.Person, known.First)).Id;
        await app.ChangeAsync(known.Person, draft, content => ProfileEdit.AddStep(content, "price", new Calculate(Engine.Rules.Calculation.PlusPercent, 10), out _));
        var after = await BetweenAsync(known, null, () => app.SaveAsync(known.Person, draft, putOut: false));
        Assert.Equal((DeliveryState.Check, null), (after.State, after.WrittenRunId));
        var run = await known.RunAsync(after.Id);
        Assert.Equal((2, CheckCode.NewVersion), (run.VersionNumber, run.Reasons[0].Code));
    }

    /// <summary>The target and the saved rules are no part of a version, and they change what goes out all the same.</summary>
    [DbTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_target_or_a_rule_that_is_changed_after_the_list_was_judged_stops_it(bool rule)
    {
        var known = await Known.BeginAsync(app);
        var key = rule ? await UseRuleAsync(known) : "";
        var after = await BetweenAsync(known, null, () => rule
            ? app.WithDbAsync(async db =>
            {
                (await db.Rules.SingleAsync(x => x.Key == key)).Content = new RuleContent([new Calculate(Engine.Rules.Calculation.Times, 2)]);
                return await db.SaveChangesAsync();
            })
            : app.PriceOfAsync(known.Target, field => field with { TechnicalName = "cost" }));
        Assert.Equal((DeliveryState.Check, null), (after.State, after.WrittenRunId));
        Assert.Contains((await known.RunAsync(after.Id)).Reasons, reason => reason.Code == CheckCode.Changed);
    }

    /// <summary>Two lists are calculated at the same moment, and both were compared with January. The one that is stored later is compared with the other one.</summary>
    [DbFact]
    public async Task Two_lists_at_the_same_moment_are_never_both_compared_with_the_same_one()
    {
        var known = await Known.BeginAsync(app);
        var sent = (await app.SendAsync(known.Person, ("a.csv", Bytes(Known.List(known.Tag, 35))), ("b.csv", Bytes(Known.List(known.Tag, 60))))).Added;
        Assert.True(await app.NextAsync() && await app.NextAsync()); // both are read
        Task? first = null;
        await app.WhileAsync($"""select 1 from "Delivery" where "Id" = {sent[0]} for update""", async waiting =>
        {
            first = app.NextAsync();
            await waiting(1); // calculated, and compared with the 40 of January
            Assert.True(await app.NextAsync());
        });
        await first!;
        await app.WorkAsync("files");
        Assert.Equal(DeliveryState.Done, (await app.DeliveryAsync(sent[1])).State);
        Assert.Equal(DeliveryState.Check, (await app.DeliveryAsync(sent[0])).State);
        Assert.Contains("60", await known.ReasonsAsync(sent[0]), StringComparison.Ordinal);
    }

    /// <summary>The program ends after the files are written and before the result is stored, and is started again.</summary>
    [DbFact]
    public async Task A_list_goes_out_once_even_when_the_program_ends_in_the_middle()
    {
        var known = await Known.BeginAsync(app);
        var sent = await ReadOnlyAsync(known, null);
        using (var stop = new CancellationTokenSource())
        {
            Task? run = null;
            await app.WhileAsync($"""select 1 from "Delivery" where "Id" = {sent} for update""", async waiting =>
            {
                run = app.NextAsync(stop.Token);
                await waiting(1);
                await stop.CancelAsync();
                await run;
            });
        }

        Assert.Equal((DeliveryState.Calculating, null), await StateAsync(sent));
        await app.WorkAsync("files");
        Assert.Equal(DeliveryState.Done, (await StateAsync(sent)).State);
        await AssertFilesAsync(known, sent, 1);
    }

    /// <summary>It was killed, so nobody has given the job back. The next one takes it over when the time is up, and finds what the first one has left.</summary>
    [DbFact]
    public async Task A_job_that_was_killed_is_done_by_the_next_one()
    {
        var known = await Known.BeginAsync(app);
        var sent = await ReadOnlyAsync(known, null);
        await app.WithDbAsync(db => db.Jobs.Where(x => x.Subject == sent).ExecuteUpdateAsync(set => set
            .SetProperty(x => x.State, JobState.Running).SetProperty(x => x.Attempt, 1).SetProperty(x => x.LockedUntil, app.Clock.GetUtcNow().UtcDateTime.AddSeconds(-1))));
        await app.WorkAsync("files");
        Assert.Equal(DeliveryState.Done, (await StateAsync(sent)).State);
        await AssertFilesAsync(known, sent, 1);

        // killed right behind the end: the list is out, and the job is there once more
        await app.WithAsync(async sp =>
        {
            sp.GetRequiredService<JobQueue>().AddRun(sent, RunOrder.Go("de"));
            await sp.GetRequiredService<AppDbContext>().SaveChangesAsync();
        });
        var before = await app.DeliveryAsync(sent);
        await app.WorkAsync("files");
        Assert.Equal(before.WrittenRunId, (await app.DeliveryAsync(sent)).WrittenRunId);
        await AssertFilesAsync(known, sent, 1);
    }

    /// <summary>A list that has gone out is only replaced by a person, whatever is asked for.</summary>
    [DbFact]
    public async Task Calculating_anew_never_replaces_a_file_by_itself()
    {
        var known = await Known.BeginAsync(app);
        var second = await known.SendAsync(Known.List(known.Tag, 41));
        var before = await known.TextAsync(second.Id);
        await Assert.ThrowsAsync<ConflictException>(() => AgainAsync(known, second.Id)); // nothing has changed, so there is nothing to do
        await known.ChangeAsync(content => ProfileEdit.AddStep(content, "name", new PutInFront("Neu: "), out _));
        Assert.Equal((DeliveryState.Done, second.WrittenRunId), await StateAsync(second.Id)); // a list that is out stays out
        await AgainAsync(known, second.Id);
        await AgainAsync(known, second.Id, isAsked: false); // a double click
        await app.WorkAsync("files");
        var after = await app.DeliveryAsync(second.Id);
        Assert.Equal((DeliveryState.Check, second.WrittenRunId), (after.State, after.WrittenRunId));
        Assert.NotEqual(after.WrittenRunId, after.RunId);
        Assert.Equal(before, await known.TextAsync(second.Id));

        await app.WithAsync(sp => sp.GetRequiredService<OtherProfile>().KeepWrittenAsync(known.Person, second.Id));
        await app.WithAsync(sp => sp.GetRequiredService<OtherProfile>().KeepWrittenAsync(known.Person, second.Id));
        Assert.Equal((DeliveryState.Done, second.WrittenRunId, second.WrittenRunId), (await app.DeliveryAsync(second.Id) is var kept ? kept.State : default, kept.RunId, kept.WrittenRunId));
        await AssertFilesAsync(known, second.Id, 1);

        await AgainAsync(known, second.Id);
        await app.WorkAsync("files");
        await known.PutOutAsync(second.Id);
        Assert.Contains("Neu: Artikel 1", await known.TextAsync(second.Id), StringComparison.Ordinal);
        await AssertFilesAsync(known, second.Id, 1);
    }

    /// <summary>The list was put out with the wrong profile. The files stay until those of the right one are there, and then none of the old ones is left.</summary>
    [DbFact]
    public async Task Another_profile_replaces_all_files_or_none()
    {
        var known = await Known.BeginAsync(app, AppRole.Editor, null, new Engine.Writing.CsvFormat(), new Engine.Writing.JsonFormat());
        var other = await known.ProfilesAsync(service => service.CopyAsync(known.Person, known.Profile));
        var second = await known.SendAsync();
        await app.WithAsync(sp => sp.GetRequiredService<OtherProfile>().ReleaseAsync(known.Person, second.Id));
        Assert.Equal((DeliveryState.Choosing, second.WrittenRunId), await StateAsync(second.Id));
        await app.OrdersAsync(orders => orders.ChooseAsync(known.Person, second.Id, other));
        await app.WorkAsync("files");
        Assert.Equal((DeliveryState.Check, second.WrittenRunId), await StateAsync(second.Id));
        await app.WithAsync(sp => sp.GetRequiredService<OtherProfile>().KeepWrittenAsync(known.Person, second.Id));
        Assert.Equal(known.Profile, (await app.DeliveryAsync(second.Id)).ProfileId); // it belongs to the supplier again whose files are there

        await app.WithAsync(sp => sp.GetRequiredService<OtherProfile>().ReleaseAsync(known.Person, second.Id));
        await app.OrdersAsync(orders => orders.ChooseAsync(known.Person, second.Id, other));
        await app.WorkAsync("files");
        var run = await known.RunAsync(second.Id);
        await app.OrdersAsync(orders => orders.PutOutAsync(known.Person, second.Id, run.Id, [run.Input.Outputs[0].Key]));
        await app.WorkAsync("files");
        Assert.Single((await app.ResultAsync(known.Person, second.Id)).Files); // the JSON file of the wrong supplier is gone too
        Assert.Equal(other, (await app.DeliveryAsync(second.Id)).ProfileId);
    }

    private async Task<string> UseRuleAsync(Known known)
    {
        var rule = await app.WithDbAsync(async db =>
        {
            var added = db.Rules.Add(new SavedRule { Name = "Mal eins " + known.Tag, NameKey = "MAL EINS " + known.Tag, Stage = RuleStage.Field, Content = new RuleContent([new Calculate(Engine.Rules.Calculation.Times, 1)]) }).Entity;
            await db.SaveChangesAsync();
            return added.Key;
        });
        await known.ChangeAsync(content => ProfileEdit.AddStep(content, "price", new SavedSteps(rule), out _));
        await known.PutOutAsync((await known.SendAsync()).Id); // the first one after a change waits
        return rule;
    }

    private async Task AgainAsync(Known known, long delivery, bool isAsked = true)
    {
        var run = (await app.DeliveryAsync(delivery)).RunId!.Value;
        await app.OrdersAsync(orders => orders.CalculateAgainAsync(known.Person, delivery, run));
        Assert.True(isAsked || (await app.WithDbAsync(db => db.Jobs.CountAsync(x => x.Subject == delivery))) == 1);
    }

    private async Task<Delivery> BetweenAsync(Known known, string? list, Func<Task> work)
    {
        var sent = await ReadOnlyAsync(known, list);
        await app.BetweenAsync(sent, work);
        return await app.DeliveryAsync(sent);
    }

    /// <summary>The list is recognised and not calculated yet.</summary>
    private async Task<long> ReadOnlyAsync(Known known, string? list)
    {
        var sent = Assert.Single((await app.SendAsync(known.Person, ("liste.csv", Bytes(list ?? Known.List(known.Tag))))).Added);
        Assert.True(await app.NextAsync());
        Assert.Equal((DeliveryState.Calculating, null), await StateAsync(sent));
        return sent;
    }

    private async Task<(DeliveryState State, long? Written)> StateAsync(long id) => await app.DeliveryAsync(id) is var delivery ? (delivery.State, delivery.WrittenRunId) : default;

    /// <summary>So many files are known, and nothing else lies in the folders.</summary>
    private async Task AssertFilesAsync(Known known, long delivery, int count)
    {
        var result = await app.ResultAsync(known.Person, delivery);
        Assert.Equal(count, result.Files.Count);
        Assert.Equal(count, await app.WithDbAsync(db => db.Files.CountAsync(file => db.Runs.Any(run => run.Id == file.RunId && run.DeliveryId == delivery))));
        foreach (var file in result.Files)
        {
            Assert.Equal(file.Size, (await app.DownloadAsync(known.Person, delivery, file)).Length);
        }

        Assert.DoesNotContain(Directory.EnumerateFiles(Path.Combine(app.DataFolder, "tmp")), file => Path.GetFileName(file).StartsWith("run-", StringComparison.Ordinal));
    }

    private static byte[] Bytes(string text) => System.Text.Encoding.UTF8.GetBytes(text);
}
