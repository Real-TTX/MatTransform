using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Engine.Rules;
using MatTransform.Infrastructure.Profiles;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Profiles;

/// <summary>Every version stays: it can be compared, and an old one holds again as a new one.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class VersionTests(TestApp app) : IClassFixture<TestApp>
{
    [DbFact]
    public async Task Going_back_to_the_first_of_three_versions_makes_the_fourth()
    {
        var known = await ThreeAsync();
        Assert.Equal(4, await RestoreAsync(known, 1, 3));
        Assert.Equal(4, await RestoreAsync(known, 1, 3)); // a double click
        Assert.Equal(4, await known.VersionAsync());
        var pair = await known.VersionsAsync(service => service.CompareAsync(known.Person, known.Profile, 1, 4));
        Assert.Empty(pair.Changes);
        Assert.Equal("Fassung 1 zurückgeholt", pair.After.Line.Title.Text("de"));

        await app.WorkAsync("files");
        var next = await known.SendAsync(); // what holds is again what the last list went out with
        Assert.Equal((DeliveryState.Done, 4), (next.State, (await known.RunAsync(next.Id)).VersionNumber));
        Assert.Equal(4, await RestoreAsync(known, 4, 4)); // that one holds already
        Assert.Equal(4, await known.VersionAsync());
    }

    [DbFact]
    public async Task Whoever_does_not_know_the_newest_version_goes_back_to_nothing()
    {
        var known = await ThreeAsync();
        await Assert.ThrowsAsync<ConflictException>(() => RestoreAsync(known, 1, 2));
        await Assert.ThrowsAsync<NotFoundException>(() => RestoreAsync(known, 9, 3));
        await Assert.ThrowsAsync<ForbiddenException>(async () => await RestoreAsync(known with { Person = await app.AddPersonAsync("Checks" + known.Tag, AppRole.Checker) }, 1, 3));
        await app.WithDbAsync(db => db.Accounts.Where(x => x.Id == known.Person.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.Role, AppRole.Checker)));
        await Assert.ThrowsAsync<ForbiddenException>(() => RestoreAsync(known, 1, 3));
        Assert.Equal(3, await known.VersionAsync());
    }

    /// <summary>Of two people who go back at the same moment one has to look again.</summary>
    [DbFact]
    public async Task Two_who_go_back_at_the_same_moment_do_not_overrun_each_other()
    {
        var known = await ThreeAsync();
        var other = known with { Person = await app.AddPersonAsync("Other" + known.Tag, AppRole.Editor) };
        Task<int>? one = null, two = null;
        await app.WhileAsync($"""select 1 from "SupplierProfile" where "Id" = {known.Profile} for update""", async waiting =>
        {
            one = RestoreAsync(known, 1, 3);
            await waiting(1);
            two = RestoreAsync(other, 2, 3);
            await waiting(2);
        });
        Assert.Equal(4, await one!);
        await Assert.ThrowsAsync<ConflictException>(() => two!);
        Assert.Equal(4, await known.VersionAsync());
    }

    [DbFact]
    public async Task Two_versions_are_compared_part_by_part()
    {
        var known = await ThreeAsync();
        var pair = await known.VersionsAsync(service => service.CompareAsync(known.Person, known.Profile, 1, null));
        Assert.Equal((1, 3, 3), (pair.Before.Line.Number, pair.After.Line.Number, pair.Current)); // beside the one that holds
        Assert.Equal([new VersionChange(VersionPart.Field, "name"), new VersionChange(VersionPart.NextTime, Asks: true)], pair.Changes);
        pair = await known.VersionsAsync(service => service.CompareAsync(known.Person, known.Profile, 3, null));
        Assert.Equal((2, 3), (pair.Before.Line.Number, pair.After.Line.Number)); // the one that holds beside the one before it
        await Assert.ThrowsAsync<NotFoundException>(() => known.VersionsAsync(service => service.CompareAsync(known.Person, known.Profile, 1, 7)));
        var (name, lines) = await known.VersionsAsync(service => service.ListAsync(known.Person, known.Profile, 9));
        Assert.Equal((known.Name, 3, 1), (name, lines.Total, lines.Page));
    }

    /// <summary>A copy does the same, and no list is taken for one of its supplier before somebody has put one out with it.</summary>
    [DbFact]
    public async Task A_copy_does_the_same_and_takes_no_list_away()
    {
        var known = await Known.BeginAsync(app);
        var copy = await known.ProfilesAsync(service => service.CopyAsync(known.Person, known.Profile));
        var view = await known.ProfilesAsync(service => service.GetAsync(known.Person, copy));
        Assert.Equal((known.Name + " (Kopie)", 1, "Kopie von " + known.Name), (view.Name, view.Version, view.Newest[0].Title.Text("de")));
        Assert.Equal(EngineJson.Write((await known.ProfilesAsync(service => service.GetAsync(known.Person, known.Profile))).Content.Profile), EngineJson.Write(view.Content.Profile));
        Assert.Equal(known.Name + " (Kopie 2)", (await known.ProfilesAsync(async service => await service.GetAsync(known.Person, await service.CopyAsync(known.Person, known.Profile)))).Name);
        var next = await known.SendAsync();
        Assert.Equal((DeliveryState.Done, known.Profile), (next.State, next.ProfileId));

        var details = await known.ProfilesAsync(service => service.GetAsync(known.Person, copy));
        await app.WithAsync(sp => sp.GetRequiredService<ProfileService>().SaveDetailsAsync(known.Person, copy, "Pellin " + known.Tag, "Zweiter Katalog", details.Seen));
        await Assert.ThrowsAsync<ConflictException>(() => app.WithAsync(sp => sp.GetRequiredService<ProfileService>().SaveDetailsAsync(known.Person, copy, "Lindvogel " + known.Tag, null, details.Seen)));
        details = await known.ProfilesAsync(service => service.GetAsync(known.Person, copy));
        Assert.Equal(("Pellin " + known.Tag, "Zweiter Katalog"), (details.Name, details.Description));
        Assert.Equal("Rule.SupplierTaken", (await Assert.ThrowsAsync<RuleException>(() => app.WithAsync(sp => sp.GetRequiredService<ProfileService>().SaveDetailsAsync(known.Person, copy, known.Name, null, details.Seen)))).Key);
    }

    [DbFact]
    public async Task Whoever_has_lost_the_right_changes_no_profile_any_more()
    {
        var known = await Known.BeginAsync(app);
        var seen = (await known.ProfilesAsync(service => service.GetAsync(known.Person, known.Profile))).Seen;
        await app.WithDbAsync(db => db.Accounts.Where(x => x.Id == known.Person.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.Role, AppRole.Checker)));
        await Assert.ThrowsAsync<ForbiddenException>(() => known.ProfilesAsync(service => service.CopyAsync(known.Person, known.Profile)));
        await Assert.ThrowsAsync<ForbiddenException>(() => app.WithAsync(sp => sp.GetRequiredService<ProfileService>().SaveDetailsAsync(known.Person, known.Profile, "Pellin " + known.Tag, null, seen)));
        Assert.Equal((known.Name, 0), await app.WithDbAsync(async db => ((await db.Profiles.SingleAsync(x => x.Id == known.Profile)).Name, await db.Profiles.CountAsync(x => x.Name.StartsWith(known.Name + " (")))));
    }

    [DbFact]
    public async Task Deleting_a_profile_puts_its_open_lists_back_and_keeps_what_has_gone_out()
    {
        var known = await Known.BeginAsync(app);
        var (check, question) = (await known.SendAsync(Known.List(known.Tag, 9)), await known.SendAsync(Known.List(known.Tag, heading: "price net")));
        var draft = (await app.OpenAsync(known.Person, known.First)).Id;
        Assert.Equal((DeliveryState.Check, DeliveryState.Question), (check.State, question.State));
        Assert.Equal(known.Name, await DeleteAsync(known.Person, known.Profile));
        foreach (var id in new[] { check.Id, question.Id })
        {
            var open = await app.DeliveryAsync(id);
            Assert.Equal((DeliveryState.Choosing, null, null, null), (open.State, open.ProfileId, open.RunId, open.Supplier));
            Assert.Equal(0, await app.WithDbAsync(db => db.Runs.CountAsync(x => x.DeliveryId == id)));
        }

        var first = await app.DeliveryAsync(known.First);
        Assert.Equal((DeliveryState.Done, known.Name), (first.State, first.Supplier));
        Assert.Contains("F-10001", await known.TextAsync(known.First), StringComparison.Ordinal);
        Assert.Equal((0, 0), await app.WithDbAsync(async db => (await db.Versions.CountAsync(x => x.ProfileId == known.Profile), await db.Drafts.CountAsync(x => x.Id == draft))));
        Assert.Equal(DeliveryState.Choosing, (await known.SendAsync()).State); // nobody knows this supplier any more
        await Assert.ThrowsAsync<NotFoundException>(() => DeleteAsync(known.Person, known.Profile));
    }

    [DbFact]
    public async Task A_profile_that_is_at_work_is_not_deleted()
    {
        var known = await Known.BeginAsync(app);
        var sent = Assert.Single((await app.SendAsync(known.Person, ("liste.csv", System.Text.Encoding.UTF8.GetBytes(Known.List(known.Tag))))).Added);
        Assert.True(await app.NextAsync());
        Assert.Equal("Rule.ProfileCalculating", (await Assert.ThrowsAsync<RuleException>(() => DeleteAsync(known.Person, known.Profile))).Key);
        await app.WorkAsync("files");
        Assert.Equal(DeliveryState.Done, (await app.DeliveryAsync(sent)).State);
        await Assert.ThrowsAsync<ForbiddenException>(async () => await DeleteAsync(await app.AddPersonAsync("Checks" + known.Tag, AppRole.Checker), known.Profile));
        await app.WithDbAsync(db => db.Accounts.Where(x => x.Id == known.Person.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.Role, AppRole.Checker)));
        await Assert.ThrowsAsync<ForbiddenException>(() => DeleteAsync(known.Person, known.Profile));
    }

    private Task<int> RestoreAsync(Known known, int number, int over) => known.VersionsAsync(service => service.RestoreAsync(known.Person, known.Profile, number, over));

    private Task<string> DeleteAsync(Person person, long profile) => app.WithAsync(sp => sp.GetRequiredService<ProfileRemover>().DeleteAsync(person, profile));

    /// <summary>A profile with three versions, whose first one is the only one that something has gone out with.</summary>
    private async Task<Known> ThreeAsync()
    {
        var known = await Known.BeginAsync(app);
        await known.ChangeAsync(content => ProfileEdit.AddStep(content, "name", new PutInFront("Neu: "), out _));
        await known.ChangeAsync(content => content with { AlwaysAsk = true });
        Assert.Equal(3, await known.VersionAsync());
        return known;
    }
}
