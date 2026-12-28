using MatTransform.Core;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Log;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Writing;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Tests.Services.Deliveries;

/// <summary>Lists of a known supplier: which go out although nobody has looked at them, and which wait.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class KnownDeliveryTests(TestApp app) : IClassFixture<TestApp>
{
    [DbFact]
    public async Task The_second_list_of_a_supplier_goes_out_without_a_click()
    {
        var known = await Known.BeginAsync(app, AppRole.Editor, null, new CsvFormat(), new JsonFormat());
        var second = await known.SendAsync(Known.List(known.Tag, 42));
        Assert.Equal((DeliveryState.Done, known.Profile, known.Name), (second.State, second.ProfileId, second.Supplier));
        Assert.Equal(second.RunId, second.WrittenRunId);
        var result = await app.ResultAsync(known.Person, second.Id);
        Assert.Equal([42, 42], result.Files.Select(file => file.Rows));
        Assert.Equal((42, 42), (result.Run!.Good, result.Run.Read));
        Assert.Contains("F-10042", await known.TextAsync(second.Id), StringComparison.Ordinal);
        var lines = (await app.LogAsync()).Where(line => line.DeliveryId == second.Id).ToList();
        Assert.Equal([LogAction.FileImported, LogAction.FileRead, LogAction.ProfileRecognised, LogAction.FilesWritten], lines.Select(line => line.Action));
        Assert.All(lines.Skip(1), line => Assert.Null(line.AccountId)); // nobody has done that
    }

    [DbFact]
    public async Task Whoever_wants_to_be_asked_is_asked()
    {
        var known = await Known.BeginAsync(app);
        await known.ChangeAsync(content => content with { AlwaysAsk = true });
        var (state, reasons) = await known.OutcomeAsync(Known.List(known.Tag));
        Assert.Equal(DeliveryState.Check, state);
        Assert.Contains("always asks", reasons, StringComparison.Ordinal);
    }

    /// <summary>What every supplier may send: a few prices more or less, some new articles, some that are gone.</summary>
    [DbFact]
    public async Task An_ordinary_list_goes_out()
    {
        var known = await Known.BeginAsync(app);
        Assert.Equal((DeliveryState.Done, ""), await known.OutcomeAsync(Known.List(known.Tag, 38, from: 4, price: i => Known.Price(i, 1.04m))));
    }

    public static TheoryData<string, string> Odd => new()
    {
        { "other articles", "None of 40" },
        { "new numbers", "new numbers" },
        { "every row twice", "more than once" },
        { "other names", "belong to another article" },
        { "a factor", "Preis netto" },
        { "prices shifted by a hundred", "Preis netto" },
        { "prices missing", "not a number" },
        { "half of the rows", "Only" },
        { "twice the rows", "Last time" },
        { "many held back", "20 rows" },
        { "columns swapped", "None of 40" },
        { "a few prices jump", "Preis netto" },
        { "names missing", "Bezeichnung" },
    };

    [DbTheory]
    [MemberData(nameof(Odd))]
    public async Task A_list_that_looks_the_same_and_is_not_waits_and_says_why(string what, string expected)
    {
        var known = await Known.BeginAsync(app);
        var (state, reasons) = await known.OutcomeAsync(what switch
        {
            "other articles" => Known.List(known.Tag, sku: i => $"T{70000 + i}", name: i => $"Schraube {i}"),
            "new numbers" => Known.List(known.Tag, sku: i => i <= 10 ? $"T{70000 + i}" : $"F-{10000 + i}"),
            "every row twice" => Known.List(known.Tag) + string.Join('\n', Known.List(known.Tag).Split('\n').Skip(1)),
            "other names" => Known.List(known.Tag, name: i => $"Schraube {i * 7}"),
            "a factor" => Known.List(known.Tag, price: i => Known.Price(i, 2)),
            "prices shifted by a hundred" => Known.List(known.Tag, price: i => Known.Price(i, 100)),
            "prices missing" => Known.List(known.Tag, price: i => i % 3 == 0 ? "auf Anfrage" : Known.Price(i)),
            "half of the rows" => Known.List(known.Tag, 20),
            "twice the rows" => Known.List(known.Tag, 135),
            "many held back" => Known.List(known.Tag, price: i => i % 2 == 0 ? "" : Known.Price(i)),
            "columns swapped" => Known.List(known.Tag, sku: i => $"Artikel {i}", name: i => $"F-{10000 + i}"),
            "a few prices jump" => Known.List(known.Tag, price: i => Known.Price(i, i % 5 == 0 ? 9 : 1)),
            _ => Known.List(known.Tag, name: _ => ""),
        });
        Assert.Equal(DeliveryState.Check, state);
        Assert.Contains(expected, reasons, StringComparison.Ordinal);
    }

    /// <summary>The profile takes the number out of the cell, so nothing in the result tells of it.</summary>
    [DbFact]
    public async Task Another_currency_in_the_cells_waits()
    {
        var known = await Known.BeginAsync(app, list: tag => Known.List(tag, price: i => $"{Known.Price(i)} €"));
        Assert.Equal((DeliveryState.Done, ""), await known.OutcomeAsync(Known.List(known.Tag, price: i => $"{Known.Price(i, 1.02m)} €")));
        var (state, reasons) = await known.OutcomeAsync(Known.List(known.Tag, price: i => $"{Known.Price(i)} $"));
        Assert.Equal(DeliveryState.Check, state);
        Assert.Matches("^Preis netto is in “USD” instead of “EUR” in 40 of 40 compared articles, e\\.g\\. F-10[0-9]{3}: [0-9.]+\\.$", reasons);
    }

    /// <summary>February has other prices. Whoever sends the file of January once more by mistake would bring the old ones back.</summary>
    [DbFact]
    public async Task A_file_that_went_out_before_waits_unless_it_was_the_last_one()
    {
        var known = await Known.BeginAsync(app);
        Assert.Equal((DeliveryState.Done, ""), await known.OutcomeAsync(Known.List(known.Tag))); // nothing has come in between
        var february = Known.List(known.Tag, price: i => Known.Price(i, 1.08m));
        Assert.Equal((DeliveryState.Done, ""), await known.OutcomeAsync(february));
        var again = await known.SendAsync();
        Assert.Equal(DeliveryState.Check, again.State);
        var reason = Assert.Single((await known.RunAsync(again.Id)).Reasons);
        Assert.Equal(CheckCode.EarlierFile, reason.Code);
        Assert.NotEqual(known.First, reason.Delivery); // the last time, and not the first
        Assert.NotEqual(again.Id, reason.Delivery);
        Assert.Equal((DeliveryState.Done, ""), await known.OutcomeAsync(february)); // it waits, so February is still the last one
    }

    /// <summary>The list before was calculated by a program that did not keep what the next one is compared with.</summary>
    [DbFact]
    public async Task The_first_list_after_the_update_waits_once()
    {
        var known = await Known.BeginAsync(app);
        await app.WithDbAsync(db => db.Runs.Where(run => run.DeliveryId == known.First).ExecuteUpdateAsync(set => set.SetProperty(run => run.Levels, Array.Empty<FieldLevel>()).SetProperty(run => run.Articles, ArticleSample.None)));
        var second = await known.SendAsync();
        Assert.Equal((DeliveryState.Check, "The last list went out before the update. From now on lists are compared."), (second.State, await known.ReasonsAsync(second.Id)));
        await known.PutOutAsync(second.Id);
        Assert.Equal((DeliveryState.Done, ""), await known.OutcomeAsync(Known.List(known.Tag)));
    }

    [DbFact]
    public async Task A_strange_list_waits_for_a_profile()
    {
        await Known.BeginAsync(app);
        var person = await app.AddPersonAsync("Strange" + Guid.NewGuid().ToString("N")[..8], AppRole.Checker);
        var delivery = await app.ReadAsync(person, "neu.csv", System.Text.Encoding.UTF8.GetBytes("sku;name;gtin;price;other;columns\n1;A;;1,00;x;y\n"));
        Assert.Equal((DeliveryState.Choosing, null, null), (delivery.State, delivery.ProfileId, delivery.RunId));
    }

    /// <summary>What a person has chosen, calculated once more or brought to a page of a supplier that MatTransform does not recognise, is never put out by itself.</summary>
    [DbFact]
    public async Task Whatever_somebody_has_chosen_by_hand_waits()
    {
        var known = await Known.BeginAsync(app);
        await app.ForgetAsync();
        var delivery = await known.SendAsync();
        Assert.Equal(DeliveryState.Choosing, delivery.State);
        await app.OrdersAsync(orders => orders.ChooseAsync(known.Person, delivery.Id, known.Profile));
        await app.WorkAsync("files");
        Assert.Equal(DeliveryState.Check, (await app.DeliveryAsync(delivery.Id)).State);
        Assert.Contains("chosen by hand", await known.ReasonsAsync(delivery.Id), StringComparison.Ordinal);

        await known.PutOutAsync(delivery.Id);
        var sent = Assert.Single((await app.DeliveriesAsync(service => service.AddAsync(known.Person, [new MatTransform.Infrastructure.Deliveries.SentFile("ganz anders.csv", 40, () => new MemoryStream("sku;price\n1;2,00\n"u8.ToArray()))], profile: known.Profile))).Added);
        await app.WorkAsync("files");
        var brought = await app.DeliveryAsync(sent);
        Assert.Equal((DeliveryState.Question, known.Profile), (brought.State, brought.ProfileId));

        sent = Assert.Single((await app.DeliveriesAsync(service => service.AddAsync(known.Person, [new MatTransform.Infrastructure.Deliveries.SentFile("liste.csv", 40, () => new MemoryStream(System.Text.Encoding.UTF8.GetBytes(Known.List(known.Tag))))], profile: known.Profile))).Added);
        await app.WorkAsync("files");
        Assert.Equal(DeliveryState.Done, (await app.DeliveryAsync(sent)).State); // recognised as well
    }

    [DbFact]
    public async Task The_first_list_after_a_change_waits_and_the_next_one_goes()
    {
        var known = await Known.BeginAsync(app);
        await known.ChangeAsync(content => ProfileEdit.AddStep(content, "price", new Calculate(Calculation.PlusPercent, 10), out _));
        var second = await known.SendAsync(Known.List(known.Tag));
        Assert.Equal(DeliveryState.Check, second.State);
        Assert.Contains("has changed", await known.ReasonsAsync(second.Id), StringComparison.Ordinal);
        await known.PutOutAsync(second.Id);
        Assert.Equal(DeliveryState.Done, (await known.SendAsync(Known.List(known.Tag))).State);
    }

    /// <summary>Nothing speaks against the new result. The files that are there may be in the shop already, so a person says when they are replaced.</summary>
    [DbFact]
    public async Task What_has_gone_out_is_never_replaced_by_itself()
    {
        var known = await Known.BeginAsync(app);
        var second = await known.SendAsync();
        await known.ChangeAsync(content => ProfileEdit.AddStep(content, "name", new TidySpaces(), out _));
        await known.PutOutAsync((await known.SendAsync()).Id); // the last list knows the change already
        await app.OrdersAsync(orders => orders.CalculateAgainAsync(known.Person, second.Id, second.RunId!.Value));
        await app.WorkAsync("files");
        var after = await app.DeliveryAsync(second.Id);
        Assert.Equal((DeliveryState.Check, second.WrittenRunId), (after.State, after.WrittenRunId));
        Assert.Equal((CheckCode.NewVersion, 2), (Assert.Single((await known.RunAsync(second.Id)).Reasons).Code, (await known.RunAsync(second.Id)).VersionNumber));
        Assert.Equal(DeliveryState.Done, (await known.SendAsync()).State); // a new list of the same kind goes
    }

    /// <summary>A change of the target changes the file for the shop, and nobody has saved a version.</summary>
    [DbFact]
    public async Task The_first_list_after_a_change_of_the_target_waits_too()
    {
        var known = await Known.BeginAsync(app);
        await app.PriceOfAsync(known.Target, field => field with { TechnicalName = "cost" });
        var second = await known.SendAsync();
        Assert.Equal(DeliveryState.Check, second.State);
        Assert.Contains("has changed", await known.ReasonsAsync(second.Id), StringComparison.Ordinal);
    }

    [DbFact]
    public async Task Without_a_list_to_compare_with_it_waits()
    {
        var known = await Known.BeginAsync(app);
        await app.DeliveriesAsync(service => service.DeleteAsync(known.Person, known.First));
        var second = await known.SendAsync();
        Assert.Equal(DeliveryState.Check, second.State);
        Assert.Contains("left to compare", await known.ReasonsAsync(second.Id), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Both are compared with January, one after the other: the second one with the first.</summary>
    [DbFact]
    public async Task Two_lists_of_a_supplier_at_once_are_compared_one_after_the_other()
    {
        var known = await Known.BeginAsync(app);
        var arrival = await app.SendAsync(known.Person, ("a.csv", System.Text.Encoding.UTF8.GetBytes(Known.List(known.Tag, 60))), ("b.csv", System.Text.Encoding.UTF8.GetBytes(Known.List(known.Tag, 35))));
        await app.WorkAsync("files");
        var (first, second) = (await app.DeliveryAsync(arrival.Added[0]), await app.DeliveryAsync(arrival.Added[1]));
        Assert.Equal((DeliveryState.Done, DeliveryState.Check), (first.State, second.State));
        Assert.Contains("60", await known.ReasonsAsync(second.Id), StringComparison.Ordinal); // not the 40 of January
    }
}
