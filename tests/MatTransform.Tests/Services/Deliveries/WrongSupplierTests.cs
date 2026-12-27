using MatTransform.Core.Deliveries;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Deliveries;

/// <summary>A list was put out for the wrong supplier. As soon as it belongs to the right one, the wrong one is as if it had never had it.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class WrongSupplierTests(TestApp app) : IClassFixture<TestApp>
{
    private static readonly TypedAnswer Always = new("price", AnswerKind.Always, "price net");

    [DbFact]
    public async Task The_next_list_is_compared_with_the_last_right_one()
    {
        var (known, other) = await BothAsync();
        var wrong = await ByHandAsync(known, Foreign(other)); // of the other one, and put out all the same
        await known.PutOutAsync(wrong.Id);
        Assert.Contains(other.Tag + "a", await ColumnsAsync(known));

        await app.OrdersAsync(orders => orders.ChooseAsync(known.Person, wrong.Id, other.Profile));
        await app.WorkAsync("files");
        Assert.Equal((DeliveryState.Check, other.Profile), (await app.DeliveryAsync(wrong.Id) is var after ? after.State : default, after.ProfileId));
        Assert.Contains(known.Tag + "a", await ColumnsAsync(known)); // so the next one is recognised again
        var next = await known.SendAsync();
        Assert.Equal((DeliveryState.Done, known.Profile), (next.State, next.ProfileId)); // like January

        await app.WithAsync(sp => sp.GetRequiredService<OtherProfile>().KeepWrittenAsync(known.Person, wrong.Id));
        Assert.Equal(known.Profile, (await app.DeliveryAsync(wrong.Id)).ProfileId);
        Assert.Contains(known.Tag + "a", await ColumnsAsync(known)); // it is not the last one any more
    }

    [DbFact]
    public async Task Whoever_keeps_the_files_after_all_has_the_supplier_know_the_list_again()
    {
        var (known, other) = await BothAsync();
        var wrong = await ByHandAsync(known, Foreign(other));
        await known.PutOutAsync(wrong.Id);
        await app.OrdersAsync(orders => orders.ChooseAsync(known.Person, wrong.Id, other.Profile));
        await app.WorkAsync("files");
        Assert.DoesNotContain(other.Tag + "a", await ColumnsAsync(known));
        await app.WithAsync(sp => sp.GetRequiredService<OtherProfile>().KeepWrittenAsync(known.Person, wrong.Id));
        Assert.Contains(other.Tag + "a", await ColumnsAsync(known));
    }

    /// <summary>The wrong list lacked a column, and somebody has said that it is called something else from now on.</summary>
    [DbTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task What_its_answers_have_taught_is_taken_back(bool isDeleted)
    {
        var (known, other) = await BothAsync();
        var wrong = await known.SendAsync(Known.List(known.Tag, heading: "price net"));
        await known.AnswerAsync(wrong.Id, Always);
        await app.WorkAsync("files");
        Assert.Equal((DeliveryState.Done, 2), ((await app.DeliveryAsync(wrong.Id)).State, await known.VersionAsync()));
        Assert.Contains("price net", await WordsAsync(known));

        await LeaveAsync(known, other, wrong.Id, isDeleted);
        Assert.Equal(3, await known.VersionAsync());
        var version = await app.WithDbAsync(db => db.Versions.AsNoTracking().SingleAsync(x => x.ProfileId == known.Profile && x.Number == 3));
        Assert.Equal("Fassung 1 zurückgeholt", version.Title.Text("de"));
        Assert.Equal("price", version.Content.Profile.Fields.Single(field => field.FieldId == "price").Column);
        Assert.DoesNotContain("price net", await WordsAsync(known));
        Assert.Equal(DeliveryState.Done, (await known.SendAsync()).State);
    }

    [DbFact]
    public async Task What_somebody_has_saved_since_then_stays()
    {
        var (known, other) = await BothAsync();
        var wrong = await known.SendAsync(Known.List(known.Tag, heading: "price net"));
        await known.AnswerAsync(wrong.Id, Always);
        await app.WorkAsync("files");
        await known.ChangeAsync(content => content with { AlwaysAsk = true });
        await LeaveAsync(known, other, wrong.Id, isDeleted: false);
        Assert.Equal(3, await known.VersionAsync());
        Assert.Contains("price net", await WordsAsync(known));
    }

    /// <summary>The way an older list came in says nothing any more, and whoever tidies up has not said that the list was wrong.</summary>
    [DbFact]
    public async Task Another_list_than_the_last_one_changes_nothing()
    {
        var (known, other) = await BothAsync();
        var second = await known.SendAsync(Known.List(known.Tag, heading: "price net"));
        await known.AnswerAsync(second.Id, Always);
        await app.WorkAsync("files");
        Assert.Equal(DeliveryState.Done, (await known.SendAsync(Known.List(known.Tag, heading: "price net"), "neu.csv")).State);
        var before = await ColumnsAsync(known);
        await LeaveAsync(known, other, second.Id, isDeleted: false);
        await LeaveAsync(known, other, known.First, isDeleted: true);
        Assert.Equal((2, before), (await known.VersionAsync(), await ColumnsAsync(known)));

        await app.WithDbAsync(db => db.Deliveries.Where(x => x.ProfileId == known.Profile).Select(x => x.Id).ToListAsync()).ContinueWith(async ids => await LeaveAsync(known, other, Assert.Single(await ids), isDeleted: true)).Unwrap();
        Assert.Equal((2, before), (await known.VersionAsync(), await ColumnsAsync(known))); // the only one is deleted: the supplier is still known by it
    }

    /// <summary>Whoever may not change profiles changes none this way either. The next list asks for the column then.</summary>
    [DbFact]
    public async Task Without_the_right_to_change_profiles_the_version_stays()
    {
        var (known, other) = await BothAsync();
        var wrong = await known.SendAsync(Known.List(known.Tag, heading: "price net"));
        await known.AnswerAsync(wrong.Id, Always);
        await app.WorkAsync("files");
        var checker = await app.AddPersonAsync("Checks" + known.Tag, AppRole.Checker);
        await app.OrdersAsync(orders => orders.ChooseAsync(checker, wrong.Id, other.Profile));
        await app.WorkAsync("files");
        Assert.Equal(2, await known.VersionAsync());
        Assert.Equal((DeliveryState.Question, known.Profile), (await known.SendAsync() is var next ? next.State : default, next.ProfileId));
    }

    private async Task LeaveAsync(Known known, Known other, long delivery, bool isDeleted)
    {
        await (isDeleted ? app.DeliveriesAsync(service => service.DeleteAsync(known.Person, delivery)) : app.OrdersAsync(orders => orders.ChooseAsync(known.Person, delivery, other.Profile)));
        await app.WorkAsync("files");
    }

    /// <summary>A list that MatTransform does not take for one of this supplier.</summary>
    private async Task<Delivery> ByHandAsync(Known known, string list)
    {
        var arrival = await app.DeliveriesAsync(service => service.AddAsync(known.Person, [new SentFile("fremd.csv", list.Length, () => new MemoryStream(System.Text.Encoding.UTF8.GetBytes(list)))], profile: known.Profile));
        await app.WorkAsync("files");
        return await app.DeliveryAsync(Assert.Single(arrival.Added));
    }

    private async Task<(Known, Known)> BothAsync()
    {
        var (known, other) = (await Known.BeginAsync(app), await Known.BeginAsync(app));
        await app.WithDbAsync(db => db.Profiles.Where(x => x.Id == known.Profile).ExecuteUpdateAsync(set => set.SetProperty(x => x.KnownColumns, Known.List(known.Tag).Split('\n')[0].Split(';')))); // the second one has made everybody forget it
        return (known, other);
    }

    private static string Foreign(Known other) => Known.List(other.Tag, sku: i => $"X-{i}", name: i => $"Lampe {i}");

    private Task<string> ColumnsAsync(Known known) => app.WithDbAsync(async db => string.Join(';', (await db.Profiles.AsNoTracking().SingleAsync(x => x.Id == known.Profile)).KnownColumns));

    private Task<List<string>> WordsAsync(Known known) => app.WithDbAsync(async db => (await db.Targets.AsNoTracking().SingleAsync(x => x.Key == known.Target)).Words.Rows.Select(row => row.Word?.Word).OfType<string>().ToList());
}
