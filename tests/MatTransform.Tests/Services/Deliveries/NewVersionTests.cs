using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Log;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Engine.Writing;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Tests.Services.Targets;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Deliveries;

/// <summary>What becomes of the lists of a supplier when somebody changes its profile, or takes it away from one of them.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class NewVersionTests(SampleApp app) : IClassFixture<SampleApp>
{
    private static readonly string Renamed = PutOut.List.Replace(";price;", ";Netto;", StringComparison.Ordinal);

    [DbFact]
    public async Task Lists_that_wait_are_calculated_again_and_say_why()
    {
        var (person, target) = await BeginAsync();
        var saved = await app.PutOutAsync(person, target, "Falkner " + person.Id);
        var waits = await app.CalculateAsync(person, saved.Profile, "wartet.csv");
        var gone = await app.CalculateAsync(person, saved.Profile, "neue spalte.csv", Renamed);
        Assert.True((await app.ResultAsync(person, gone)).Run!.IsBlocked);
        await PointToAsync(person, gone, "Netto"); // from now on the price stands in another column

        var good = (await app.ResultAsync(person, gone)).Run!;
        Assert.Equal((2, 5, false), (good.VersionNumber, good.Good, good.IsBlocked));
        var run = (await app.ResultAsync(person, waits)).Run!;
        Assert.Equal((2, true), (run.VersionNumber, run.IsBlocked));
        Assert.Equal((CheckCode.ColumnsMissing, CheckCode.NewVersion), (run.Reasons[0].Code, run.Reasons[^1].Code)); // what is grave comes first
        Assert.Equal("Das Profil hat jetzt Fassung 2.", run.Reasons[^1].Text("de"));
    }

    [DbFact]
    public async Task A_list_that_has_gone_out_stays_so_when_it_cannot_go_out_again()
    {
        var (person, target) = await BeginAsync();
        var saved = await app.PutOutAsync(person, target, "Falkner " + person.Id);
        var delivery = saved.Delivery!.Value;
        var before = await app.ResultAsync(person, delivery);
        var other = await app.CalculateAsync(person, saved.Profile, "neue spalte.csv", Renamed);
        await PointToAsync(person, other, "Netto");
        Assert.Equal((DeliveryState.Done, before.Run!.Id), ((await app.DeliveryAsync(delivery)).State, (await app.ResultAsync(person, delivery)).Run!.Id)); // nobody touches it

        await app.OrdersAsync(orders => orders.PutOutAsync(person, delivery, before.Run.Id, Keys(before.Run)));
        await app.WorkAsync("files");
        var after = await app.ResultAsync(person, delivery);
        Assert.Equal(DeliveryState.Done, (await app.DeliveryAsync(delivery)).State);
        Assert.Equal(before.Files.Select(file => file.Id), after.Files.Select(file => file.Id));
        Assert.Equal((before.Written!.Id, before.Written.Id), (after.Written!.Id, after.Shown!.Id));
        Assert.Equal((CheckCode.ColumnsMissing, CheckCode.NewVersion), (after.Stopped[0].Code, after.Stopped[^1].Code));

        await PointToAsync(person, other, "price"); // the old column is right again, so it can go out after all
        after = await app.ResultAsync(person, delivery);
        Assert.Equal((3, false, 2), (after.Run!.VersionNumber, after.Run.IsBlocked, after.Files.Count));
        await app.OrdersAsync(orders => orders.PutOutAsync(person, delivery, after.Run.Id, Keys(after.Run)));
        await app.WorkAsync("files");
        Assert.Equal((DeliveryState.Done, 3), ((await app.DeliveryAsync(delivery)).State, (await app.ResultAsync(person, delivery)).Written!.VersionNumber));
    }

    [DbFact]
    public async Task The_wrong_profile_can_be_taken_away_again_and_what_has_gone_out_stays()
    {
        var (person, target) = await BeginAsync();
        var (right, wrong) = (await app.PutOutAsync(person, target, "Falkner " + person.Id), await app.PutOutAsync(person, target, "Pellin " + person.Id));
        var delivery = await app.CalculateAsync(person, wrong.Profile, "liste.csv");
        Assert.True((await app.DeliveriesAsync(service => service.GetAsync(person, delivery))).CanRelease);
        var draft = await app.ReopenAsync(person, delivery);
        var choice = await ChoicesAsync(person, delivery);
        Assert.True(choice!.HasProfile);
        Assert.DoesNotContain(choice.Profiles, one => one.Id == wrong.Profile);
        Assert.Contains(choice.Profiles, one => one.Id == right.Profile);
        await app.OrdersAsync(orders => orders.ChooseAsync(person, delivery, wrong.Profile)); // nothing else was chosen
        var same = await app.DeliveryAsync(delivery);
        Assert.Equal((DeliveryState.Check, wrong.Profile), (same.State, same.ProfileId));

        var useless = same.RunId;
        await app.OrdersAsync(orders => orders.ChooseAsync(person, delivery, right.Profile));
        await app.OrdersAsync(orders => orders.ChooseAsync(person, delivery, right.Profile)); // a second click
        var free = await app.DeliveryAsync(delivery);
        Assert.Equal((DeliveryState.Calculating, right.Profile, "Falkner " + person.Id, null), (free.State, free.ProfileId, free.Supplier, free.RunId));
        Assert.False(await app.WithDbAsync(db => db.Runs.AnyAsync(x => x.Id == useless)));
        Assert.Null((await app.WithDbAsync(db => db.Drafts.SingleAsync(x => x.Id == draft))).DeliveryId); // the changes stay, without the list
        var lines = (await app.LogAsync()).Where(line => line.DeliveryId == delivery).ToList();
        Assert.Single(lines, line => line.Action == LogAction.ProfileReleased);
        Assert.Equal(2, lines.Count(line => line.Action == LogAction.ProfileChosen)); // the wrong one and the right one
        Assert.Null(await ChoicesAsync(person, delivery)); // not while it is being calculated
        await Assert.ThrowsAsync<ConflictException>(() => app.OrdersAsync(orders => orders.ChooseAsync(person, delivery, wrong.Profile)));
        await app.WorkAsync("files");
        var run = (await app.ResultAsync(person, delivery)).Run!;
        await app.OrdersAsync(orders => orders.PutOutAsync(person, delivery, run.Id, Keys(run)));
        await Assert.ThrowsAsync<ConflictException>(() => app.OrdersAsync(orders => orders.ChooseAsync(person, delivery, wrong.Profile))); // not while it is being written
        await app.WorkAsync("files");
        var written = await app.DeliveryAsync(delivery);
        var (begun, _) = await app.WithAsync(sp => sp.GetRequiredService<ProfileStart>().BeginAsync(person, delivery, "Lindvogel " + person.Id, target)); // it is a new supplier after all
        free = await app.DeliveryAsync(delivery);
        Assert.Equal((DeliveryState.Drafting, null, written.WrittenRunId, written.WrittenRunId), (free.State, free.ProfileId, free.RunId, free.WrittenRunId));
        Assert.Equal(delivery, (await app.WithDbAsync(db => db.Drafts.SingleAsync(x => x.Id == begun))).DeliveryId);
        Assert.NotEmpty((await app.ResultAsync(person, delivery)).Files);
        await Assert.ThrowsAsync<ConflictException>(() => app.OrdersAsync(orders => orders.ChooseAsync(person, delivery, wrong.Profile)));
    }

    [DbFact]
    public async Task Changes_from_another_list_are_never_taken_along_unasked()
    {
        var (person, target) = await BeginAsync();
        var saved = await app.PutOutAsync(person, target, "Tannhof " + person.Id);
        var other = await app.CalculateAsync(person, saved.Profile, "neu.csv");
        var draft = await app.ReopenAsync(person, saved.Delivery!.Value);
        Assert.Equal((draft, false), (await OpenAsync(saved.Delivery.Value, null))); // the same list: they are simply still there

        var asked = await app.OpenAsync(person, other);
        Assert.Equal((draft, true, $"Tannhof {person.Id}.csv"), (asked.Id, asked.IsAsking, asked.From));
        Assert.Equal(saved.Delivery, (await app.WithDbAsync(db => db.Drafts.SingleAsync(x => x.Id == draft))).DeliveryId); // nothing has happened yet
        Assert.Equal((draft, false), await OpenAsync(other, true));
        Assert.Equal(1, (await app.OutputAsync(person, draft)).Draft.Saved!.Changes);
        Assert.Equal((draft, false), await OpenAsync(saved.Delivery.Value, false));
        Assert.Equal(0, (await app.OutputAsync(person, draft)).Draft.Saved!.Changes);
        Assert.Equal((draft, false), await OpenAsync(other, null)); // without changes there is nothing to ask

        async Task<(long, bool)> OpenAsync(long delivery, bool? keep)
        {
            var opened = await app.OpenAsync(person, delivery, keep);
            return (opened.Id, opened.IsAsking);
        }
    }

    /// <summary>Has the price come from another column, with this list, and saves that.</summary>
    private async Task PointToAsync(Person person, long delivery, string column)
    {
        var draft = (await app.OpenAsync(person, delivery)).Id;
        var revision = (await app.OutputAsync(person, draft)).Draft.Revision;
        await app.BenchAsync(service => service.ChangeAsync(person, draft, revision, (content, _) => ProfileEdit.SetColumn(content, "price", column, [])));
        await app.SaveAsync(person, draft, putOut: false);
        await app.WorkAsync("files");
    }

    private Task<ProfileChoice?> ChoicesAsync(Person person, long delivery) => app.WithAsync(sp => sp.GetRequiredService<ProfileStart>().GetAsync(person, delivery));

    private async Task<(Person Person, string Target)> BeginAsync() =>
        (await app.AddPersonAsync("New" + Guid.NewGuid().ToString("N")[..8], AppRole.Editor), await app.TargetAsync(new CsvFormat()));

    private static List<string> Keys(DeliveryRun run) => [.. run.Input.Outputs.Select(output => output.Key)];
}
