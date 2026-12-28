using MatTransform.Core.Deliveries;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Core.Targets;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Infrastructure.Targets;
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
        Assert.Equal("Zurück zu Fassung 1, die Liste gehört nicht dazu", version.Title.Text("de"));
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
        var left = await LeaveAsync(known, other, wrong.Id, isDeleted: false);
        Assert.Equal(3, await known.VersionAsync());
        Assert.Contains("price net", await WordsAsync(known));
        Assert.Equal((known.Profile, known.Name, "price net"), (left!.Profile, left.Supplier, Assert.Single(left.Columns))); // and the page says so
    }

    /// <summary>The first wrong list taught a column, the second one another. Whichever leaves first, nothing of either is left.</summary>
    [DbTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Two_lessons_are_taken_back_in_any_order(bool isNewestFirst)
    {
        var (known, other) = await BothAsync();
        var first = await TaughtAsync(known, Known.List(known.Tag, heading: "price net"), Always);
        var second = await TaughtAsync(known, Known.List(known.Tag, heading: "price net").Replace("sku;name", "sku;titel", StringComparison.Ordinal), new TypedAnswer("name", AnswerKind.Always, "titel"));
        Assert.Equal(3, await known.VersionAsync());

        Assert.Null(await LeaveAsync(known, other, isNewestFirst ? second : first, isDeleted: false));
        Assert.Equal(isNewestFirst ? "price net name" : "price net titel", await ReadsAsync(known)); // the list that stays still holds
        Assert.Contains("price net", await WordsAsync(known));
        Assert.Null(await LeaveAsync(known, other, isNewestFirst ? first : second, isDeleted: false));
        Assert.Equal("price name", await ReadsAsync(known));
        Assert.DoesNotContain(await app.WithDbAsync(async db => (await db.Targets.AsNoTracking().SingleAsync(x => x.Key == known.Target)).Words.Rows), row => row.LearnedFrom is not null);
        Assert.Contains(known.Tag + "a", await ColumnsAsync(known));
        Assert.Equal(DeliveryState.Done, (await known.SendAsync()).State);
    }

    /// <summary>A word that somebody has put behind another field is a decision of that person.</summary>
    [DbFact]
    public async Task A_word_that_somebody_has_corrected_stays()
    {
        var (known, other) = await BothAsync();
        var wrong = await TaughtAsync(known, Known.List(known.Tag, heading: "price net"), Always);
        var manager = await app.ManagerAsync();
        await app.WithAsync(async sp =>
        {
            var targets = sp.GetRequiredService<TargetService>();
            var target = await sp.GetRequiredService<AppDbContext>().Targets.Where(x => x.Key == known.Target).Select(x => x.Id).SingleAsync();
            var parts = (await targets.GetAsync(manager, target)).Parts;
            var row = parts.Words.Rows.Single(row => row.Delivery == wrong);
            await targets.SaveWordAsync(manager, target, row.Key, new WordInput("price net", "weight"), parts.SeenWord(row.Key));
        });
        await LeaveAsync(known, other, wrong, isDeleted: false);
        Assert.Equal("price name", await ReadsAsync(known));
        Assert.Contains("price net", await WordsAsync(known));
    }

    /// <summary>The same word learned from another list of the same supplier earlier: a word is only learned once, and the first list keeps it.</summary>
    [DbFact]
    public async Task A_word_from_a_list_that_stays_stays()
    {
        var (known, other) = await BothAsync();
        await TaughtAsync(known, Known.List(known.Tag, heading: "price net"), Always);
        var back = await TaughtAsync(known, Known.List(known.Tag), new TypedAnswer("price net", AnswerKind.Always, "price"));
        await LeaveAsync(known, other, back, isDeleted: false);
        Assert.Equal("price net name", await ReadsAsync(known));
        Assert.Contains("price net", await WordsAsync(known));
    }

    /// <summary>A person has gone back to the old column in between, and the wrong list has asked for the new one again.</summary>
    [DbFact]
    public async Task A_word_of_a_list_that_stays_outlives_a_wrong_list_that_has_used_it()
    {
        var (known, other) = await BothAsync();
        await TaughtAsync(known, Known.List(known.Tag, heading: "price net"), Always);
        await known.ChangeAsync(content => ProfileEdit.SetColumn(content, "price", "price", []));
        var wrong = await TaughtAsync(known, Known.List(known.Tag, heading: "price net"), Always);
        Assert.Null(await LeaveAsync(known, other, wrong, isDeleted: false));
        Assert.Equal("price name", await ReadsAsync(known));
        Assert.Contains("price net", await WordsAsync(known));
    }

    /// <summary>The second of three is taken back first. That made a version which says what the first has taught, and it goes with the first.</summary>
    [DbFact]
    public async Task A_version_that_took_a_lesson_back_holds_no_other_lesson()
    {
        var (known, other) = await BothAsync();
        var titled = Known.List(known.Tag, heading: "price net").Replace("sku;name", "sku;titel", StringComparison.Ordinal);
        var first = await TaughtAsync(known, Known.List(known.Tag, heading: "price net"), Always);
        var second = await TaughtAsync(known, titled, new TypedAnswer("name", AnswerKind.Always, "titel"));
        await LeaveAsync(known, other, second, isDeleted: false);
        var third = await TaughtAsync(known, titled + "\n", new TypedAnswer("name", AnswerKind.Always, "titel"));
        await LeaveAsync(known, other, first, isDeleted: false);
        Assert.Equal("price net titel", await ReadsAsync(known));
        Assert.Null(await LeaveAsync(known, other, third, isDeleted: false));
        Assert.Equal("price name", await ReadsAsync(known));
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
        var left = await app.WithAsync(sp => sp.GetRequiredService<OrderService>().ChooseAsync(checker, wrong.Id, other.Profile));
        await app.WorkAsync("files");
        Assert.Equal((2, "price net"), (await known.VersionAsync(), Assert.Single(left!.Columns)));
        Assert.Equal((DeliveryState.Question, known.Profile), (await known.SendAsync() is var next ? next.State : default, next.ProfileId));
    }

    private async Task<LessonLeft?> LeaveAsync(Known known, Known other, long delivery, bool isDeleted)
    {
        var left = await (isDeleted ? app.DeliveriesAsync(service => service.DeleteAsync(known.Person, delivery)) : app.WithAsync(sp => sp.GetRequiredService<OrderService>().ChooseAsync(known.Person, delivery, other.Profile)));
        await app.WorkAsync("files");
        return left;
    }

    /// <summary>Sends a list that lacks a column, says what it is called from now on, and lets it go out.</summary>
    private async Task<long> TaughtAsync(Known known, string list, TypedAnswer answer)
    {
        var delivery = (await known.SendAsync(list)).Id;
        await known.AnswerAsync(delivery, answer);
        await app.WorkAsync("files");
        if ((await app.DeliveryAsync(delivery)).State == DeliveryState.Check)
        {
            await known.PutOutAsync(delivery);
        }

        Assert.Equal(DeliveryState.Done, (await app.DeliveryAsync(delivery)).State);
        return delivery;
    }

    /// <summary>The columns of the price and the name in the newest version.</summary>
    private Task<string> ReadsAsync(Known known) => app.WithDbAsync(async db =>
    {
        var content = (await db.Versions.AsNoTracking().Where(x => x.ProfileId == known.Profile).OrderByDescending(x => x.Number).FirstAsync()).Content;
        return $"{ProfileEdit.Of(content, "price").Column} {ProfileEdit.Of(content, "name").Column}";
    });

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
