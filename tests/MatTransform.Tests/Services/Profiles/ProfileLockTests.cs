using MatTransform.Core;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Profiles;
using MatTransform.Engine.Rules;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Infrastructure.Profiles;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Profiles;

/// <summary>Lists arrive, are answered and go out while somebody changes or deletes their profile. Everybody takes the delivery first, then the profile, the target and the draft.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class ProfileLockTests(TestApp app) : IClassFixture<TestApp>
{
    /// <summary>The list goes out and the profile learns: that takes all four. At the same moment others want the profile, the target, and the delivery.</summary>
    [DbFact]
    public async Task A_version_is_restored_and_the_profile_deleted_while_a_list_goes_out_and_is_learned_from()
    {
        var known = await Known.BeginAsync(app);
        await known.ChangeAsync(content => ProfileEdit.AddStep(content, "name", new PutInFront("Neu: "), out _));
        var second = await known.SendAsync(Known.List(known.Tag, heading: "price net"));
        await known.AnswerAsync(second.Id, new TypedAnswer("price", AnswerKind.Always, "price net"));
        await app.WorkAsync("files");
        Assert.Equal(DeliveryState.Check, (await app.DeliveryAsync(second.Id)).State); // the profile was changed since January
        var run = await known.RunAsync(second.Id);
        await app.OrdersAsync(orders => orders.PutOutAsync(known.Person, second.Id, run.Id, [.. run.Input.Outputs.Select(output => output.Key)]));
        Task? work = null, restore = null, delete = null;
        await app.WhileAsync($"""select 1 from "Target" where "Key" = {known.Target} for update""", async waiting =>
        {
            work = app.WorkAsync("files"); // holds the delivery and the profile, and waits for the target to put a word into it
            await waiting(1);
            restore = known.VersionsAsync(service => service.RestoreAsync(known.Person, known.Profile, 1, 2));
            await waiting(2);
            delete = app.WithAsync(sp => sp.GetRequiredService<ProfileRemover>().DeleteAsync(known.Person, known.Profile));
            await waiting(3);
        });
        await work!;
        await Assert.ThrowsAsync<ConflictException>(() => restore!); // there is a third version by now
        Assert.Equal("Rule.ProfileCalculating", (await Assert.ThrowsAsync<RuleException>(() => delete!)).Key); // the list of January waits, so it follows the new version
        await app.WorkAsync("files");
        await app.WithAsync(sp => sp.GetRequiredService<ProfileRemover>().DeleteAsync(known.Person, known.Profile));
        var after = await app.DeliveryAsync(second.Id);
        Assert.Equal((DeliveryState.Done, null), (after.State, after.ProfileId));
        Assert.NotNull(after.WrittenRunId);
    }

    /// <summary>A list comes to the profile while it is being deleted. Nobody waits for ever, and the list does not hang on a profile that is gone.</summary>
    [DbFact]
    public async Task A_list_arrives_while_its_profile_is_deleted()
    {
        var known = await Known.BeginAsync(app);
        var second = await known.SendAsync(Known.List(known.Tag, 9));
        var third = Assert.Single((await app.SendAsync(known.Person, ("liste.csv", System.Text.Encoding.UTF8.GetBytes(Known.List(known.Tag))))).Added);
        Task? read = null, delete = null;
        await app.WhileAsync($"""select 1 from "Delivery" where "Id" = {second.Id} for update""", async waiting =>
        {
            delete = app.WithAsync(sp => sp.GetRequiredService<ProfileRemover>().DeleteAsync(known.Person, known.Profile));
            await waiting(1);
            read = app.NextAsync();
            await read; // recognised, so it is a list of this profile now, which the other one has not seen
        });
        Assert.Equal("Rule.ProfileCalculating", (await Assert.ThrowsAsync<RuleException>(() => delete!)).Key);
        await app.WorkAsync("files");
        Assert.Equal(DeliveryState.Done, (await app.DeliveryAsync(third)).State);
        await app.WithAsync(sp => sp.GetRequiredService<ProfileRemover>().DeleteAsync(known.Person, known.Profile));
        Assert.Equal(0, await app.WithDbAsync(db => db.Deliveries.CountAsync(x => x.ProfileId == known.Profile)));
    }

    /// <summary>Everything that a page can start for one list and its profile, again and again at the same time. Whoever comes too late is told so, and the database never has to end anybody.</summary>
    [DbFact]
    public async Task Everything_at_once_ends_without_a_deadlock()
    {
        var known = await Known.BeginAsync(app);
        await known.ChangeAsync(content => ProfileEdit.AddStep(content, "name", new PutInFront("Neu: "), out _));
        var lists = new List<long>();
        var other = await known.ProfilesAsync(service => service.CopyAsync(known.Person, known.Profile));
        for (var i = 0; i < 6; i++)
        {
            lists.Add((await known.SendAsync(Known.List(known.Tag, heading: i % 2 == 0 ? "price" : "price net"))).Id);
        }

        await Task.WhenAll(Enumerable.Range(0, 6).SelectMany(round => new[]
        {
            TryAsync(() => app.WorkAsync("files")),
            TryAsync(async () => await known.VersionsAsync(async service => await service.RestoreAsync(known.Person, known.Profile, (round % 2) + 1, await known.VersionAsync()))),
            TryAsync(() => known.AnswerAsync(lists[1 + (round % 2 * 2)], new TypedAnswer("price", AnswerKind.Always, "price net"))),
            TryAsync(() => app.OrdersAsync(orders => orders.ChooseAsync(known.Person, lists[round % 4], other))),
            TryAsync(() => app.DeliveriesAsync(service => service.DeleteAsync(known.Person, lists[4 + (round % 2)]))),
            TryAsync(() => app.OrdersAsync(orders => orders.ChooseAsync(known.Person, lists[round % 4], known.Profile))),
            TryAsync(() => known.PutOutAsync(lists[round % 4])),
            TryAsync(() => app.WithAsync(sp => sp.GetRequiredService<OtherProfile>().KeepWrittenAsync(known.Person, lists[round % 4]))),
            TryAsync(async () => await known.ProfilesAsync(service => service.CopyAsync(known.Person, known.Profile))),
        }));
        await app.WorkAsync("files");
        await app.WithAsync(sp => sp.GetRequiredService<ProfileRemover>().DeleteAsync(known.Person, known.Profile));
        Assert.All(await app.WithDbAsync(db => db.Deliveries.AsNoTracking().Where(x => lists.Contains(x.Id)).ToListAsync()), delivery => Assert.True(delivery.State is DeliveryState.Choosing or DeliveryState.Done || delivery.ProfileId == other));

        static async Task TryAsync(Func<Task> work)
        {
            try
            {
                await work();
            }
            catch (Exception ex) when (ex is ConflictException or RuleException or NotFoundException || (ex is InvalidOperationException && ex is not DbUpdateException && !ex.ToString().Contains("40P01", StringComparison.Ordinal)))
            {
                // too late, or nothing to do at this moment
            }
        }
    }
}
