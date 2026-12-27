using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Log;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Writing;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Infrastructure.Profiles;
using MatTransform.Infrastructure.Workbench;
using MatTransform.Tests.Services.Targets;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Profiles;

/// <summary>A draft becomes a version, and nobody loses anything on the way.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class SavingTests(SampleApp app) : IClassFixture<SampleApp>
{
    [DbFact]
    public async Task The_first_version_takes_the_name_and_the_draft_is_gone()
    {
        var (person, draft) = await BeginAsync("Falkner");
        var saved = await app.SaveAsync(person, draft, putOut: false);
        Assert.Equal((1, true), (saved.Number, saved.IsNew));
        var profile = await app.WithDbAsync(db => db.Profiles.AsNoTracking().SingleAsync(x => x.Id == saved.Profile));
        Assert.Equal(("Falkner " + person.Id, "sku"), (profile.Name, profile.KnownColumns[0]));
        Assert.Equal(DeliveryState.Calculating, (await app.DeliveryAsync(saved.Delivery!.Value)).State);
        await app.WorkAsync("files");
        var result = await app.ResultAsync(person, saved.Delivery.Value);
        Assert.Equal((DeliveryState.Check, null, 5), ((await app.DeliveryAsync(saved.Delivery.Value)).State, result.Written, result.Run!.Good)); // only saved, so nothing has gone out
        Assert.False(await app.WithDbAsync(db => db.Drafts.AnyAsync(x => x.Id == draft)));
        Assert.Equal("Angelegt", (await VersionsAsync(saved.Profile))[0].Title.Text("de"));
    }

    [DbFact]
    public async Task Saving_twice_at_the_same_moment_gives_one_version_and_one_calculation()
    {
        var (person, draft) = await BeginAsync("Pellin");
        var view = await app.OutputAsync(person, draft);
        var order = new SaveOrder(view.Draft.Revision, true, view.Output!.Seen);
        var all = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => app.SaveAsync(person, draft, order)));
        Assert.Single(all.Select(saved => (saved.Profile, saved.Delivery, saved.Number)).Distinct());
        Assert.Single(all, saved => saved.IsNew);
        Assert.Equal(1, await app.WithDbAsync(db => db.Jobs.CountAsync(x => x.Subject == all[0].Delivery)));
        Assert.Single(await VersionsAsync(all[0].Profile));
    }

    [DbFact]
    public async Task Of_two_people_with_the_same_profile_the_second_one_is_told_and_loses_nothing()
    {
        var (person, draft) = await BeginAsync("Tannhof");
        var saved = await app.SaveAsync(person, draft);
        await app.WorkAsync("files");
        var other = await app.AddPersonAsync("Berta" + person.Id, AppRole.Editor);
        var (mine, theirs) = (await app.ReopenAsync(person, saved.Delivery!.Value), await app.ReopenAsync(other, saved.Delivery.Value));
        Assert.NotEqual(mine, theirs);

        Assert.Equal(2, (await app.SaveAsync(other, theirs, putOut: false)).Number);
        await app.WorkAsync("files");
        var view = await app.OutputAsync(person, mine);
        Assert.Equal((1, 2, other.Name, true, 1), (view.Draft.Saved!.Began, view.Draft.Saved.Current, view.Draft.Saved.By, view.Draft.Saved.IsOvertaken, view.Draft.Saved.Changes));
        await Assert.ThrowsAsync<ConflictException>(() => app.SaveAsync(person, mine, new SaveOrder(view.Draft.Revision)));
        Assert.Contains(new FixedValue(person.Name), ProfileEdit.StepsOf((await app.OutputAsync(person, mine)).Content, "name"));

        var last = await app.SaveAsync(person, mine, new SaveOrder(view.Draft.Revision, Over: 2));
        Assert.Equal((3, true), (last.Number, last.IsNew));
        Assert.Equal([1, 2, 3], (await VersionsAsync(saved.Profile)).Select(version => version.Number)); // the one of the other is still there
    }

    /// <summary>The person sees the own changes beside what the other one has saved, and not what that one has changed.</summary>
    [DbFact]
    public async Task What_the_other_one_has_saved_stands_beside_the_own_changes()
    {
        var (person, draft) = await BeginAsync("Pellin");
        var saved = await app.SaveAsync(person, draft);
        await app.WorkAsync("files");
        var other = await app.AddPersonAsync("Berta" + person.Id, AppRole.Editor);
        var (mine, theirs) = (await app.ReopenAsync(person, saved.Delivery!.Value), (await app.OpenAsync(other, saved.Delivery.Value)).Id);
        await app.ChangeAsync(other, theirs, content => content with { AlwaysAsk = true });
        await app.SaveAsync(other, theirs, putOut: false);
        await app.WorkAsync("files");
        var pair = await app.WithAsync(sp => sp.GetRequiredService<VersionService>().CompareDraftAsync(person, mine));
        Assert.Equal((2, other.Name, mine), (pair.Saved.Line.Number, pair.Saved.Line.AuthorName, pair.Draft));
        Assert.Equal([new VersionChange(VersionPart.Field, "name"), new VersionChange(VersionPart.NextTime)], pair.Changes);
        await Assert.ThrowsAsync<NotFoundException>(() => app.WithAsync(sp => sp.GetRequiredService<VersionService>().CompareDraftAsync(other, mine)));
    }

    [DbFact]
    public async Task Two_who_have_changed_the_same_are_not_in_each_others_way()
    {
        var (person, draft) = await BeginAsync("Lindvogel");
        var saved = await app.SaveAsync(person, draft);
        await app.WorkAsync("files");
        var other = await app.AddPersonAsync("Berta" + person.Id, AppRole.Editor);
        var (mine, theirs) = (await app.ReopenAsync(person, saved.Delivery!.Value, new PutInFront("Neu: ")), await app.ReopenAsync(other, saved.Delivery.Value, new PutInFront("Neu: ")));
        await app.SaveAsync(other, theirs, putOut: false);
        await app.WorkAsync("files");
        var view = await app.OutputAsync(person, mine);
        Assert.Equal((true, false, 0, other.Name), (view.Draft.Saved!.IsSame, view.Draft.Saved.IsOvertaken, view.Draft.Saved.Changes, view.Draft.Saved.By));

        await app.ChangeAsync(person, mine, content => content with { AlwaysAsk = true }); // from here on it is a change of what the other one has saved
        view = await app.OutputAsync(person, mine);
        Assert.Equal((false, false, 1), (view.Draft.Saved!.IsSame, view.Draft.Saved.IsOvertaken, view.Draft.Saved.Changes));
        Assert.Equal(3, (await app.SaveAsync(person, mine, putOut: false)).Number);
    }

    [DbFact]
    public async Task Two_people_who_save_at_the_same_moment_make_two_versions_or_one_is_told()
    {
        var (person, draft) = await BeginAsync("Tannhof");
        var saved = await app.SaveAsync(person, draft);
        await app.WorkAsync("files");
        var orders = new List<(Person Person, long Draft, SaveOrder Order)>();
        for (var i = 0; i < 3; i++)
        {
            var one = await app.AddPersonAsync($"Team{i}x{person.Id}", AppRole.Editor);
            var id = await app.ReopenAsync(one, saved.Delivery!.Value);
            orders.Add((one, id, new SaveOrder((await app.OutputAsync(one, id)).Draft.Revision)));
        }

        var tries = await Task.WhenAll(orders.Select(one => Record.ExceptionAsync(() => app.SaveAsync(one.Person, one.Draft, one.Order))));
        Assert.Single(tries, one => one is null);
        Assert.All(tries.OfType<Exception>(), one => Assert.True(one is ConflictException or RuleException { Key: "Rule.StillCalculating" }, one.ToString()));
        Assert.Equal(2, (await VersionsAsync(saved.Profile)).Count);
        Assert.Equal(2, await app.WithDbAsync(db => db.Drafts.CountAsync(x => x.ProfileId == saved.Profile))); // what the others have typed is still there
    }

    [DbFact]
    public async Task Whoever_saves_without_a_change_makes_no_version()
    {
        var (person, draft) = await BeginAsync("Lindvogel");
        var saved = await app.SaveAsync(person, draft);
        await app.WorkAsync("files");
        var again = (await app.OpenAsync(person, saved.Delivery!.Value)).Id;
        var view = await app.OutputAsync(person, again);
        Assert.Equal(0, view.Draft.Saved!.Changes);
        var same = await app.SaveAsync(person, again, new SaveOrder(view.Draft.Revision, true, view.Output!.Seen));
        Assert.Equal((1, false), (same.Number, same.IsNew));
        await app.WorkAsync("files");
        Assert.Equal(DeliveryState.Done, (await app.DeliveryAsync(saved.Delivery!.Value)).State);
        Assert.Single(await VersionsAsync(saved.Profile));
    }

    [DbFact]
    public async Task Discarding_goes_back_to_what_is_saved()
    {
        var (person, draft) = await BeginAsync("Falkner");
        var saved = await app.SaveAsync(person, draft);
        await app.WorkAsync("files");
        var again = await app.ReopenAsync(person, saved.Delivery!.Value);
        var revision = (await app.OutputAsync(person, again)).Draft.Revision;
        await Assert.ThrowsAsync<ConflictException>(() => DiscardAsync(revision - 1));
        Assert.Equal(1, await DiscardAsync(revision));
        Assert.Equal(0, (await app.OutputAsync(person, again)).Draft.Saved!.Changes);

        Task<int> DiscardAsync(int seen) => app.WithAsync(sp => sp.GetRequiredService<DraftOpener>().DiscardAsync(person, again, seen));
    }

    [DbFact]
    public async Task Nobody_opens_the_draft_of_somebody_else()
    {
        var (person, draft) = await BeginAsync("Pellin");
        var saved = await app.SaveAsync(person, draft);
        await app.WorkAsync("files");
        var again = await app.ReopenAsync(person, saved.Delivery!.Value);
        var other = await app.AddPersonAsync("Curious" + person.Id, AppRole.Editor);
        await Assert.ThrowsAsync<NotFoundException>(() => app.OutputAsync(other, again));
        await Assert.ThrowsAsync<NotFoundException>(() => app.SaveAsync(other, again, new SaveOrder(1)));
        await Assert.ThrowsAsync<NotFoundException>(() => app.WithAsync(sp => sp.GetRequiredService<DraftOpener>().DiscardAsync(other, again, 1)));
    }

    [DbFact]
    public async Task A_name_that_a_profile_has_cannot_be_taken_again()
    {
        var (person, draft) = await BeginAsync("Tannhof");
        var saved = await app.SaveAsync(person, draft);
        var second = await app.ReadAsync(person, "noch.csv", Lists.Csv());
        var target = await app.WithDbAsync(db => db.Targets.OrderBy(x => x.Id).Select(x => x.Key).FirstAsync());
        var name = ("Tannhof " + person.Id).ToUpperInvariant();
        Assert.Equal("Rule.SupplierTaken", (await Assert.ThrowsAsync<RuleException>(() => StartAsync(start => start.BeginAsync(person, second.Id, name, target)))).Key);
        Assert.Equal((null, (long?)saved.Profile), await StartAsync(start => start.FindAsync(person, " " + name)));
    }

    [DbFact]
    public async Task Without_a_name_nothing_is_saved()
    {
        var (person, draft) = await BeginAsync("Falkner");
        await app.WithDbAsync(db => db.Drafts.Where(x => x.Id == draft).ExecuteUpdateAsync(set => set.SetProperty(x => x.Name, " ").SetProperty(x => x.NameKey, " " + draft)));
        var view = await app.OutputAsync(person, draft);
        Assert.Equal("Rule.SupplierMissing", (await Assert.ThrowsAsync<RuleException>(() => app.SaveAsync(person, draft, new SaveOrder(view.Draft.Revision)))).Key);
        Assert.True(await app.WithDbAsync(db => db.Drafts.AnyAsync(x => x.Id == draft)));
    }

    [DbFact]
    public async Task An_old_page_and_a_result_that_nobody_has_seen_put_nothing_out()
    {
        var (person, draft) = await BeginAsync("Pellin");
        var view = await app.OutputAsync(person, draft);
        await Assert.ThrowsAsync<ConflictException>(() => app.SaveAsync(person, draft, new SaveOrder(view.Draft.Revision - 1, true, view.Output!.Seen)));
        await Assert.ThrowsAsync<ConflictException>(() => app.SaveAsync(person, draft, new SaveOrder(view.Draft.Revision, true, "something else")));
        await app.BenchAsync(service => service.SetOutputsAsync(person, draft, view.Draft.Revision, []));
        var none = await app.OutputAsync(person, draft);
        Assert.Equal(CheckCode.NoOutput, none.Output!.Block!.Code);
        Assert.Equal("Rule.OutputMissing", (await Assert.ThrowsAsync<RuleException>(() => app.SaveAsync(person, draft, new SaveOrder(none.Draft.Revision, true, none.Output.Seen)))).Key);
        await Assert.ThrowsAsync<ConflictException>(() => app.BenchAsync(service => service.SetOutputsAsync(person, draft, none.Draft.Revision, ["nothing"])));
        Assert.Equal(1, (await app.SaveAsync(person, draft, new SaveOrder(none.Draft.Revision))).Number);
    }

    [DbFact]
    public async Task The_log_says_who_has_saved_what()
    {
        var (person, draft) = await BeginAsync("Lindvogel");
        var saved = await app.SaveAsync(person, draft);
        await app.WorkAsync("files");
        await app.SaveAsync(person, await app.ReopenAsync(person, saved.Delivery!.Value));
        var lines = (await app.LogAsync()).Where(line => line.ProfileId == saved.Profile && line.Action == LogAction.ProfileSaved).ToList();
        Assert.Equal(2, lines.Count);
        Assert.All(lines, line => Assert.Equal(person.Name, line.ActorName));
        Assert.Contains("Bezeichnung", (await VersionsAsync(saved.Profile))[1].Title.Text("de"), StringComparison.Ordinal);
    }

    private async Task<(Person Person, long Draft)> BeginAsync(string supplier)
    {
        var person = await app.AddPersonAsync("Saver" + Guid.NewGuid().ToString("N")[..8], AppRole.Editor);
        return (person, await app.BeginAsync(person, await app.TargetAsync(new CsvFormat(), new JsonFormat()), $"{supplier} {person.Id}"));
    }

    private Task<List<ProfileVersion>> VersionsAsync(long profile) => app.WithDbAsync(db => db.Versions.AsNoTracking().Where(x => x.ProfileId == profile).OrderBy(x => x.Number).ToListAsync());

    private Task<T> StartAsync<T>(Func<ProfileStart, Task<T>> work) => app.WithAsync(sp => work(sp.GetRequiredService<ProfileStart>()));
}
