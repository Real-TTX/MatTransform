using System.Text;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Profiles;
using MatTransform.Core.Documents;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Deliveries;

/// <summary>An older list looks like any other when its articles are compared. What tells it is when it came and what went out before.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class ListOrderTests(TestApp app) : IClassFixture<TestApp>
{
    /// <summary>Nobody can tell from the files which of the two is newer, and the first one in the list of files need not be the older one.</summary>
    [DbTheory]
    [InlineData(1.02, 1.04)]
    [InlineData(1.04, 1.02)]
    public async Task Of_two_lists_that_come_together_the_second_one_waits(double first, double second)
    {
        var known = await Known.BeginAsync(app);
        var arrival = await app.SendAsync(known.Person, ("mai.csv", Bytes(Priced(known, first))), ("april.csv", Bytes(Priced(known, second))));
        await app.WorkAsync("files");
        Assert.Equal([DeliveryState.Done, DeliveryState.Check], [(await app.DeliveryAsync(arrival.Added[0])).State, (await app.DeliveryAsync(arrival.Added[1])).State]);
        var reason = Assert.Single((await known.RunAsync(arrival.Added[1])).Reasons);
        Assert.Equal((CheckCode.CameTogether, arrival.Added[0], "Kam zusammen mit „mai.csv“. Welche ist neuer?"), (reason.Code, reason.Delivery, reason.Text("de")));

        await known.PutOutAsync(arrival.Added[1]);
        Assert.Equal((DeliveryState.Done, ""), await known.OutcomeAsync(Priced(known, second * 1.01))); // alone again
    }

    [DbFact]
    public async Task Lists_of_two_suppliers_that_come_together_both_go()
    {
        var (known, other) = (await Known.BeginAsync(app), await Known.BeginAsync(app));
        await app.WithDbAsync(db => db.Profiles.Where(x => x.Id == known.Profile).ExecuteUpdateAsync(set => set.SetProperty(x => x.KnownColumns, Known.List(known.Tag).Split('\n', 2)[0].Split(';')))); // the second one has made everybody forget it
        var arrival = await app.SendAsync(known.Person, ("a.csv", Bytes(Priced(known, 1.02))), ("b.csv", Bytes(Priced(other, 1.02))));
        await app.WorkAsync("files");
        Assert.Equal([DeliveryState.Done, DeliveryState.Done], [(await app.DeliveryAsync(arrival.Added[0])).State, (await app.DeliveryAsync(arrival.Added[1])).State]);
    }

    /// <summary>Somebody has opened last month's list and saved it once more. The file is another one, and the prices are the old ones.</summary>
    [DbTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Prices_that_went_out_before_wait_in_a_new_file_too(bool isCleared)
    {
        var known = await Known.BeginAsync(app);
        Assert.Equal((DeliveryState.Done, ""), await known.OutcomeAsync(Priced(known, 1.04)));
        if (isCleared)
        {
            await app.CopyAsync(await app.WithDbAsync(db => db.Deliveries.Where(x => x.ProfileId == known.Profile && x.Id != known.First).Select(x => x.Id).SingleAsync()), 10);
            await app.WithDbAsync(db => db.Settings.ExecuteUpdateAsync(set => set.SetProperty(x => x.KeepDeliveries, 10)));
            await app.CareAsync();
            Assert.False(await app.WithDbAsync(db => db.Deliveries.AnyAsync(x => x.Id == known.First)));
        }

        var january = Known.List(known.Tag).TrimEnd().Split('\n');
        var again = await known.SendAsync(string.Join('\n', [january[0], .. january[1..].Reverse()]));
        var reason = Assert.Single((await known.RunAsync(again.Id)).Reasons);
        Assert.Equal((DeliveryState.Check, CheckCode.EarlierPrices, isCleared ? null : known.First), (again.State, reason.Code, reason.Delivery));
        Assert.StartsWith("Articles and prices are exactly those of ", reason.Text("en"), StringComparison.Ordinal);
        Assert.Equal((DeliveryState.Done, ""), await known.OutcomeAsync(Priced(known, 1.04) + "\n")); // those of the last list may come again
    }

    /// <summary>The columns fit nobody, so a person has said whose list it is. Another person who only answers for a column has not looked at the prices.</summary>
    [DbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_list_that_was_brought_to_a_supplier_waits_after_an_answer_too(bool isChosen)
    {
        var known = await Known.BeginAsync(app);
        await app.ForgetAsync();
        var list = Known.List(known.Tag, heading: "price net");
        long id;
        if (isChosen)
        {
            var delivery = await known.SendAsync(list);
            Assert.Equal(DeliveryState.Choosing, delivery.State);
            id = delivery.Id;
            await app.OrdersAsync(orders => orders.ChooseAsync(known.Person, id, known.Profile));
        }
        else
        {
            id = Assert.Single((await app.DeliveriesAsync(service => service.AddAsync(known.Person, [new SentFile("liste.csv", list.Length, () => new MemoryStream(Bytes(list)))], profile: known.Profile))).Added);
        }

        await app.WorkAsync("files");
        Assert.Equal(DeliveryState.Question, (await app.DeliveryAsync(id)).State);
        Assert.False((await app.WithAsync(sp => sp.GetRequiredService<QuestionService>().GetAsync(known.Person, id)))!.MayGo); // and the page does not promise it
        await known.AnswerAsync(id, new TypedAnswer("price", AnswerKind.Once, "price net"));
        await app.WorkAsync("files");
        Assert.Equal(DeliveryState.Check, (await app.DeliveryAsync(id)).State);
        Assert.Equal(CheckCode.ChosenByHand, Assert.Single((await known.RunAsync(id)).Reasons).Code);
    }

    /// <summary>One slip of the keyboard among 262 prices, and "valid from" of the next month in every row.</summary>
    [DbFact]
    public async Task A_single_price_waits_and_a_later_day_does_not()
    {
        var known = await Known.BeginAsync(app, list: tag => Dated(tag, "01.01.2027"));
        Assert.Equal((DeliveryState.Done, ""), await known.OutcomeAsync(Dated(known.Tag, "01.02.2027")));
        var (state, reasons) = await known.OutcomeAsync(Dated(known.Tag, "01.03.2027", i => i == 131 ? "112,40" : "11,24"));
        Assert.Equal((DeliveryState.Check, "Preis netto has jumped a lot in 1 of 262 compared articles, e.g. F-10131: 112.40 instead of 11.24."), (state, reasons));
    }

    private static string Dated(string tag, string day, Func<int, string>? price = null) => Known.List(tag, 262, price: price ?? (_ => "11,24")).Replace($"{tag}b", "since", StringComparison.Ordinal).Replace(";x;y;z", $";{day};y;z", StringComparison.Ordinal);

    private static string Priced(Known known, double times) => Known.List(known.Tag, price: i => Known.Price(i, (decimal)times));

    private static byte[] Bytes(string list) => Encoding.UTF8.GetBytes(list);
}
