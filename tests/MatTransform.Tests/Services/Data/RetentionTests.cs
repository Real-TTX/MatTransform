using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Rights;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Log;
using MatTransform.Infrastructure.Profiles;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Data;

/// <summary>Which deliveries are deleted by themselves, and which never are.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class RetentionTests(TestApp app) : IClassFixture<TestApp>
{
    private const int Kept = 10;

    [DbFact]
    public async Task Of_each_supplier_as_many_finished_ones_stay_as_somebody_wants()
    {
        var (known, other) = (await Known.BeginAsync(app), await Known.BeginAsync(app));
        var copies = await app.CopyAsync(known.First, Kept - 1);
        await KeepAsync(Kept);
        await app.CareAsync();
        Assert.Equal([known.First, .. copies], await FinishedAsync(known.Profile)); // exactly as many as may stay

        copies.AddRange(await app.CopyAsync(known.First, 1, hours: 100));
        await app.CareAsync();
        Assert.Equal(copies, await FinishedAsync(known.Profile)); // one more, and the oldest goes
        Assert.Equal([other.First], await FinishedAsync(other.Profile));
        Assert.False(Directory.Exists(app.FolderOf(known.First)));
        Assert.All(copies, id => Assert.True(Directory.Exists(app.FolderOf(id))));
        Assert.Equal(["1"], (await app.LogAsync()).Last(line => line.Action == LogAction.DeliveriesCleared).Values);

        await KeepAsync(0); // all of them
        await app.CopyAsync(copies[^1], 5);
        await app.CareAsync();
        Assert.Equal(Kept + 5, (await FinishedAsync(known.Profile)).Count);
    }

    [DbFact]
    public async Task When_it_went_out_counts_and_not_when_it_came()
    {
        await KeepAsync(Kept);
        var known = await Known.BeginAsync(app);
        var newer = await app.CopyAsync(known.First, Kept, hours: -500); // they came later, but went out before
        await app.CareAsync();
        Assert.Equal([known.First, .. newer.Skip(1)], await FinishedAsync(known.Profile));
    }

    [DbTheory]
    [InlineData(DeliveryState.Check)]
    [InlineData(DeliveryState.Question)]
    [InlineData(DeliveryState.Failed)]
    [InlineData(DeliveryState.Choosing)]
    [InlineData(DeliveryState.Calculating)]
    public async Task What_waits_for_somebody_stays_however_old_it_is(DeliveryState state)
    {
        await KeepAsync(Kept);
        var known = await Known.BeginAsync(app);
        await app.CopyAsync(known.First, 2 * Kept);
        await app.StateAsync(known.First, state);
        await app.CareAsync();
        Assert.Equal(state, (await app.DeliveryAsync(known.First)).State);
        Assert.Equal(Kept, (await FinishedAsync(known.Profile)).Count);
    }

    /// <summary>It is finished, but its newest result has not gone out, so somebody has to decide.</summary>
    [DbFact]
    public async Task A_newer_result_that_has_not_gone_out_keeps_its_delivery()
    {
        await KeepAsync(Kept);
        var known = await Known.BeginAsync(app);
        var copies = await app.CopyAsync(known.First, 2 * Kept);
        await app.WithDbAsync(async db => await db.Deliveries.Where(x => x.Id == known.First).ExecuteUpdateAsync(set => set.SetProperty(x => x.RunId, (long?)null)));
        await app.CareAsync();
        Assert.Equal([known.First, .. copies.Skip(Kept)], await FinishedAsync(known.Profile));
    }

    /// <summary>A delivery that was given to this supplier later was calculated with the profile of another one, and nothing is compared with it.</summary>
    [DbFact]
    public async Task The_list_that_the_next_one_is_compared_with_stays_also_behind_others()
    {
        await KeepAsync(Kept);
        var (other, known) = (await Known.BeginAsync(app), await Known.BeginAsync(app));
        var foreign = await app.CopyAsync(other.First, Kept + 2);
        await app.WithDbAsync(db => db.Deliveries.Where(x => foreign.Contains(x.Id)).ExecuteUpdateAsync(set => set.SetProperty(x => x.ProfileId, known.Profile)));
        await app.CareAsync();
        Assert.Equal([known.First, .. foreign.Skip(2)], await FinishedAsync(known.Profile));
        Assert.Equal(DeliveryState.Done, (await known.SendAsync(name: "nächste.csv")).State); // it goes out by itself, because there is something to compare it with
    }

    /// <summary>The next list is compared with the last one, and that one with the one before when it is calculated anew.</summary>
    [DbFact]
    public async Task The_last_two_that_the_profile_has_written_stay_and_not_the_third()
    {
        await KeepAsync(Kept);
        var (other, known) = (await Known.BeginAsync(app), await Known.BeginAsync(app));
        var own = await app.CopyAsync(known.First, 2);
        var foreign = await app.CopyAsync(other.First, Kept, hours: 100);
        await app.WithDbAsync(db => db.Deliveries.Where(x => foreign.Contains(x.Id)).ExecuteUpdateAsync(set => set.SetProperty(x => x.ProfileId, known.Profile)));
        await app.CareAsync();
        Assert.Equal([.. own, .. foreign], await FinishedAsync(known.Profile));
    }

    /// <summary>What may go is found first and held afterwards. In between somebody may have deleted a newer one by hand, and then the older one is among those that stay.</summary>
    [DbFact]
    public async Task A_delivery_that_has_moved_up_in_the_meantime_stays()
    {
        await KeepAsync(Kept);
        var known = await Known.BeginAsync(app);
        var copies = await app.CopyAsync(known.First, Kept);
        Task? care = null;
        await app.WhileAsync($"""delete from "Delivery" where "Id" = {copies[^1]}""", async waiting =>
        {
            await app.WhileAsync($"""select 1 from "SupplierProfile" where "Id" = {known.Profile} for update""", async inner =>
            {
                care = app.CareAsync();
                await inner(1);
            });
        }, stays: true);
        await care!;
        Assert.Contains(known.First, await FinishedAsync(known.Profile));
    }

    /// <summary>The page says on which day the list went out last, so the day never goes back.</summary>
    [DbFact]
    public async Task Of_the_same_list_the_last_day_is_remembered()
    {
        await KeepAsync(Kept);
        var known = await Known.BeginAsync(app);
        var delivery = await app.DeliveryAsync(known.First);
        var later = new DateTime(2099, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        await app.WithDbAsync(db => db.Database.ExecuteSqlAsync($"""insert into "PastList" ("ProfileId", "Sha256", "Prices", "At") values ({known.Profile}, {delivery.Sha256}, '', {later})"""));
        await app.CopyAsync(known.First, Kept, hash: new string('0', 64));
        await app.CareAsync();
        Assert.DoesNotContain(known.First, await FinishedAsync(known.Profile));
        Assert.Equal(later, await app.WithDbAsync(db => db.PastLists.Where(x => x.ProfileId == known.Profile).Select(x => x.At).SingleAsync()));
    }

    [DbFact]
    public async Task A_delivery_with_which_somebody_changes_a_profile_stays()
    {
        await KeepAsync(Kept);
        var known = await Known.BeginAsync(app);
        await app.OpenAsync(known.Person, known.First);
        await app.CopyAsync(known.First, 2 * Kept);
        await app.CareAsync();
        Assert.Contains(known.First, await FinishedAsync(known.Profile));
    }

    [DbFact]
    public async Task The_same_old_list_is_still_known_when_its_delivery_is_gone()
    {
        await KeepAsync(Kept);
        var known = await Known.BeginAsync(app);
        await known.PutOutAsync((await known.SendAsync(Known.List(known.Tag, price: i => Known.Price(i, 1.02m)), "februar.csv")).Id);
        var last = await app.WithDbAsync(db => db.Deliveries.Where(x => x.ProfileId == known.Profile).MaxAsync(x => x.Id));
        await app.CopyAsync(last, Kept, hours: 24);
        await app.CareAsync();
        Assert.False(await app.WithDbAsync(db => db.Deliveries.AnyAsync(x => x.Id == known.First)));

        var again = await known.SendAsync(name: "noch einmal januar.csv"); // the list of January once more
        var reason = Assert.Single((await known.RunAsync(again.Id)).Reasons, one => one.Code == CheckCode.EarlierFile);
        Assert.Equal((DeliveryState.Check, (long?)null), (again.State, reason.Delivery));
        Assert.DoesNotContain('{', reason.Text("de"));
        await app.WithAsync(sp => sp.GetRequiredService<ProfileRemover>().DeleteAsync(known.Person, known.Profile));
        Assert.False(await app.WithDbAsync(db => db.PastLists.AnyAsync(x => x.ProfileId == known.Profile)));
    }

    [DbFact]
    public async Task Of_a_supplier_without_a_profile_the_newest_stay_too()
    {
        await KeepAsync(Kept);
        var known = await Known.BeginAsync(app);
        var copies = await app.CopyAsync(known.First, Kept + 3);
        await app.WithDbAsync(db => db.Deliveries.Where(x => x.ProfileId == known.Profile).ExecuteUpdateAsync(set => set.SetProperty(x => x.ProfileId, (long?)null).SetProperty(x => x.Supplier, known.Name)));
        await app.CareAsync();
        Assert.Equal(copies.Skip(3), await app.WithDbAsync(db => db.Deliveries.Where(x => x.Supplier == known.Name).OrderBy(x => x.Id).Select(x => x.Id).ToListAsync()));
    }

    [DbFact]
    public async Task A_file_that_nobody_could_read_goes_after_a_month()
    {
        var person = await app.AddPersonAsync("Unread", AppRole.Editor);
        var old = (await app.ReadAsync(person, "kaputt.pdf", "%PDF-1.4"u8.ToArray())).Id;
        Assert.Equal(DeliveryState.Unreadable, (await app.DeliveryAsync(old)).State);
        app.Clock.Move(TimeSpan.FromDays(29));
        await app.CareAsync();
        Assert.True(await app.WithDbAsync(db => db.Deliveries.AnyAsync(x => x.Id == old)));
        app.Clock.Move(TimeSpan.FromDays(2));
        await app.CareAsync();
        Assert.False(await app.WithDbAsync(db => db.Deliveries.AnyAsync(x => x.Id == old)));
    }

    /// <summary>Who has gone home while holding a delivery holds it only until the next hour.</summary>
    [DbFact]
    public async Task What_somebody_works_on_at_that_moment_is_left_for_the_next_time()
    {
        await KeepAsync(Kept);
        var known = await Known.BeginAsync(app);
        await app.CopyAsync(known.First, Kept);
        await app.WhileAsync($"""select 1 from "Delivery" where "Id" = {known.First} for update""", async _ =>
        {
            await app.CareAsync(); // it does not wait
            Assert.Contains(known.First, await FinishedAsync(known.Profile));
        });
        await app.CareAsync();
        Assert.DoesNotContain(known.First, await FinishedAsync(known.Profile));
    }

    [DbFact]
    public async Task The_log_goes_back_one_year_and_the_history_as_far_as_its_delivery()
    {
        await KeepAsync(0);
        var known = await Known.BeginAsync(app);
        var history = await LinesAsync(known.First);
        app.Clock.Move(TimeSpan.FromDays(364));
        await app.CareAsync();
        var lines = (await app.LogAsync()).Count;
        app.Clock.Move(TimeSpan.FromDays(2));
        await app.CareAsync();
        Assert.True((await app.LogAsync()).Count < lines);
        Assert.Equal(history, await LinesAsync(known.First));

        // nobody compares with a first list that was deleted by hand, but it is not the first one again
        await app.DeliveriesAsync(deliveries => deliveries.DeleteAsync(known.Person, known.First));
        await app.CareAsync();
        var next = await known.SendAsync(name: "nächstes jahr.csv");
        Assert.DoesNotContain((await known.RunAsync(next.Id)).Reasons, reason => reason.Code == CheckCode.FirstTime);
    }

    [DbFact]
    public async Task A_file_that_is_missing_on_the_disk_is_said_and_not_offered()
    {
        var known = await Known.BeginAsync(app);
        var before = await app.ResultAsync(known.Person, known.First);
        Assert.Empty(before.Gone);
        Assert.True((await app.DeliveriesAsync(deliveries => deliveries.GetAsync(known.Person, known.First))).HasOriginal);
        foreach (var file in Directory.EnumerateFiles(app.FolderOf(known.First)))
        {
            File.Delete(file);
        }

        Assert.Equal(before.Files.Select(file => file.Id).Order(), (await app.ResultAsync(known.Person, known.First)).Gone.Order());
        Assert.False((await app.DeliveriesAsync(deliveries => deliveries.GetAsync(known.Person, known.First))).HasOriginal);
        using var browser = await app.BrowserAsync(known.Person);
        var page = await browser.GetAsync($"/deliveries/{known.First}");
        Assert.Contains("Dateien dieser Lieferung sind nicht mehr auf dem Server.", page.Text, StringComparison.Ordinal);
        Assert.Contains("Datei fehlt", page.Text, StringComparison.Ordinal);
        Assert.DoesNotContain($"/deliveries/{known.First}/files/", page.Html, StringComparison.Ordinal);
        Assert.DoesNotContain($"/deliveries/{known.First}/original", page.Html, StringComparison.Ordinal);
    }

    private Task KeepAsync(int number) => app.WithDbAsync(db => db.Settings.ExecuteUpdateAsync(set => set.SetProperty(x => x.KeepDeliveries, number)));

    private Task<int> LinesAsync(long delivery) => app.WithDbAsync(db => db.Log.CountAsync(x => x.DeliveryId == delivery));

    private Task<List<long>> FinishedAsync(long profile) => app.WithDbAsync(db => db.Deliveries.Where(x => x.ProfileId == profile && x.State == DeliveryState.Done).OrderBy(x => x.Id).Select(x => x.Id).ToListAsync());
}
