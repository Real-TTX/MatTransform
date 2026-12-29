using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Bench;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Core.Targets;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Writing;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Infrastructure.Profiles;
using MatTransform.Infrastructure.Workbench;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Deliveries;

/// <summary>Whatever a person has started waits for a person, also when nothing speaks against the list.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class ByHandTests(TestApp app) : IClassFixture<TestApp>
{
    /// <summary>Profile, target and rules are the same. Only MatTransform itself is newer.</summary>
    [DbFact]
    public async Task Calculated_again_after_an_update_it_waits()
    {
        var known = await Known.BeginAsync(app);
        await app.ForgetAsync();
        var delivery = await known.SendAsync();
        await app.OrdersAsync(orders => orders.ChooseAsync(known.Person, delivery.Id, known.Profile));
        await app.WorkAsync("files");
        await app.WithDbAsync(db => db.Runs.Where(x => x.DeliveryId == delivery.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.AppVersion, "older")));
        var run = (await app.DeliveryAsync(delivery.Id)).RunId!.Value;
        await app.OrdersAsync(orders => orders.CalculateAgainAsync(known.Person, delivery.Id, run));
        await app.WorkAsync("files");
        var after = await app.DeliveryAsync(delivery.Id);
        Assert.Equal((DeliveryState.Check, "Neu gerechnet."), (after.State, Assert.Single((await known.RunAsync(delivery.Id)).Reasons).Text("de")));
        Assert.NotEqual(run, after.RunId);
    }

    [DbFact]
    public async Task Tried_again_after_a_failure_it_waits()
    {
        var known = await Known.BeginAsync(app);
        var delivery = await FailedAsync(known, FileTrouble.TooSlow);
        await app.DeliveriesAsync(service => service.RetryAsync(known.Person, delivery));
        await app.WorkAsync("files");
        Assert.Equal((DeliveryState.Check, null), (await app.DeliveryAsync(delivery) is var after ? after.State : default, after.WrittenRunId));
    }

    /// <summary>A new version starts every open list of its supplier, but not the one that has brought the program down.</summary>
    [DbTheory]
    [InlineData(FileTrouble.TooSlow, DeliveryState.Check)]
    [InlineData(FileTrouble.TooLargeForServer, DeliveryState.Failed)]
    public async Task A_new_version_starts_no_list_that_is_too_large(FileTrouble trouble, DeliveryState expected)
    {
        var known = await Known.BeginAsync(app);
        var delivery = await FailedAsync(known, trouble);
        await known.ChangeAsync(content => content with { AlwaysAsk = true });
        Assert.Equal(expected, (await app.DeliveryAsync(delivery)).State);
    }

    [DbFact]
    public async Task An_older_version_brings_its_target_back()
    {
        var known = await Known.BeginAsync(app);
        var other = await app.TargetAsync(new CsvFormat());
        await known.ChangeAsync(content => content with { Target = other });
        Assert.Equal(other, await TargetAsync(known));
        Assert.Equal(3, await known.VersionsAsync(service => service.RestoreAsync(known.Person, known.Profile, 1, 2)));
        Assert.Equal(known.Target, await TargetAsync(known));
    }

    private Task<string> TargetAsync(Known known) => app.WithDbAsync(db => db.Profiles.Where(x => x.Id == known.Profile).Select(x => db.Targets.Single(target => target.Id == x.TargetId).Key).SingleAsync());

    /// <summary>A list like the last one that could not be calculated.</summary>
    private async Task<long> FailedAsync(Known known, FileTrouble trouble)
    {
        var id = Assert.Single((await app.SendAsync(known.Person, ("liste.csv", System.Text.Encoding.UTF8.GetBytes(Known.List(known.Tag))))).Added);
        Assert.True(await app.NextAsync()); // read, and not calculated yet
        await app.WithDbAsync(async db =>
        {
            await db.Jobs.Where(x => x.Subject == id).ExecuteDeleteAsync();
            var delivery = await db.Deliveries.SingleAsync(x => x.Id == id);
            Assert.Equal((DeliveryState.Calculating, known.Profile), (delivery.State, delivery.ProfileId));
            (delivery.State, delivery.Reason) = (DeliveryState.Failed, new DeliveryReason(trouble));
            return await db.SaveChangesAsync();
        });
        return id;
    }
}
