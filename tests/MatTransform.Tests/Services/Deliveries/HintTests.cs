using System.Text;
using MatTransform.Core.Accounts;
using MatTransform.Core.Bench;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;
using MatTransform.Engine.Writing;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Tests.Services.Targets;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Deliveries;

/// <summary>What stops nothing, and what somebody still has to know before a list goes out.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class HintTests(SampleApp app) : IClassFixture<SampleApp>
{
    private const string List = "sku;name;price\n1;Hammer;2,00\n2;Zange;\n3;Feile;auf Anfrage\n4;Säge;\n";

    [DbFact]
    public async Task Articles_without_a_price_go_out_and_are_counted()
    {
        var (person, target) = await BeginAsync(new CsvFormat());
        await OptionalAsync(target);
        var draft = await app.BeginAsync(person, target, "Falkner " + person.Id, List);
        await app.BenchAsync(service => service.ChangeAsync(person, draft, 1, (content, _) => ProfileEdit.AddStep(content, "price", new EmptyWhen("auf Anfrage"), out var _)));
        Assert.Equal((3, false), Of(Assert.Single((await app.OutputAsync(person, draft)).Output!.Findings)));
        var saved = await app.SaveAsync(person, draft);
        await app.WorkAsync("files");
        var written = (await app.ResultAsync(person, saved.Delivery!.Value)).Written!;
        Assert.Equal((4, 0), (written.Good, written.HeldBack));
        var finding = Assert.Single(written.Findings);
        Assert.Equal((3, false), Of(finding));
        Assert.Equal(("price", true), (finding.Field, finding.IsWithoutPrice));
        Assert.Equal([3, 4, 5], finding.FirstRows);

        // a price that no file wants is nobody's trouble
        await app.WithDbAsync(async db =>
        {
            var output = await db.Outputs.SingleAsync(output => db.Targets.Any(x => x.Id == output.TargetId && x.Key == target));
            output.Content = output.Content with { Fields = ["sku", "name"] };
            return await db.SaveChangesAsync();
        });
        Assert.Empty((await app.ResultAsync(person, await app.CalculateAsync(person, saved.Profile, "ohne.csv", List))).Run!.Findings);

        static (int, bool) Of(CountedFinding finding) => (finding.Rows, finding.Blocks);
    }

    [DbFact]
    public async Task A_price_that_nobody_has_mapped_is_missing_everywhere()
    {
        var (person, target) = await BeginAsync(new CsvFormat());
        await OptionalAsync(target);
        var draft = await app.BeginAsync(person, target, "Falkner " + person.Id, List.Replace("price", "Sonstiges", StringComparison.Ordinal));
        var view = await app.OutputAsync(person, draft);
        Assert.Equal(("price", 4, false), (view.Output!.Findings[0].Field, view.Output.Findings[0].Rows, view.Output.Findings[0].Blocks));
        Assert.False(view.Marks.Single(mark => mark.Key == "price").IsFilled);
    }

    /// <summary>The sample has a list price and prices for tiers too. A supplier who names none of them must not get the same hint with every list.</summary>
    [DbFact]
    public async Task Only_the_price_that_every_article_has_is_missed_when_nobody_has_mapped_it()
    {
        var (person, _) = await BeginAsync();
        var draft = await app.BeginAsync(person, "articles", "Pellin " + person.Id, "Artikel-Nr.;Bezeichnung;Netto-EK;UVP;Preis ab 10\n1;Lampe;2,00;;1,80\n2;Kabel;3,00;4,00;\n");
        await app.BenchAsync(service => service.ChangeAsync(person, draft, 1, (content, _) => new[] { ("currency", "EUR"), ("tax_rate", "19"), ("pack_size", "1") }
            .Aggregate(content, (all, one) => ProfileEdit.AddStep(all, one.Item1, new FixedValue(one.Item2), out var _))));
        Assert.Equal([("price_list", 1)], await MissingAsync());
        await PointAsync("price_list", null);
        Assert.Empty(await MissingAsync());
        await PointAsync("tier2_price", "Preis ab 10");
        Assert.Empty(await MissingAsync());
        await PointAsync("price_net", null);
        Assert.Equal([("price_net", 2)], await MissingAsync());

        async Task<IEnumerable<(string, int)>> MissingAsync() => (await app.OutputAsync(person, draft)).Output!.Findings.Where(finding => finding.IsWithoutPrice).Select(finding => (finding.Field!, finding.Rows));

        async Task PointAsync(string field, string? column)
        {
            var revision = (await app.OutputAsync(person, draft)).Draft.Revision;
            await app.BenchAsync(service => service.ChangeAsync(person, draft, revision, (content, _) => ProfileEdit.SetColumn(content, field, column, [])));
        }
    }

    [DbFact]
    public async Task Another_list_in_the_file_is_named_until_somebody_has_decided()
    {
        var (person, target) = await BeginAsync(new CsvFormat());
        var delivery = await app.ReadAsync(person, "lindvogel.json", TwoLists());
        Assert.Equal(["articles", "accessories"], delivery.Found!.Others!.All);
        var (draft, _) = await app.WithAsync(sp => sp.GetRequiredService<ProfileStart>().BeginAsync(person, delivery.Id, "Lindvogel " + person.Id, target));
        var view = await app.OutputAsync(person, draft);
        Assert.False(view.Others!.IsKnown);
        Assert.Contains(view.Output!.Reasons, reason => reason is { Code: CheckCode.OtherLists, IsHint: true, Blocks: false });

        var saved = await app.SaveAsync(person, draft);
        await app.WorkAsync("files");
        Assert.Equal([CheckCode.OtherLists], await HintsAsync(delivery.Id)); // nobody has decided, so it is said every time
        Assert.Equal([CheckCode.OtherLists], await HintsAsync(await NextAsync("zwei.json", TwoLists())));

        var again = (await app.OpenAsync(person, delivery.Id)).Id;
        await app.BenchAsync(async service => await service.ConfirmListAsync(person, again, (await app.OutputAsync(person, again)).Draft.Revision));
        view = await app.OutputAsync(person, again);
        Assert.True(view.Others!.IsKnown);
        Assert.DoesNotContain(view.Output!.Reasons, reason => reason.IsHint);
        await app.SaveAsync(person, again);
        await app.WorkAsync("files");
        Assert.Empty(await HintsAsync(delivery.Id));
        var next = await NextAsync("drei.json", TwoLists());
        Assert.Empty(await HintsAsync(next)); // the same lists again
        Assert.Contains((await app.ResultAsync(person, next)).Run!.Reasons, reason => reason.Code == CheckCode.KnownLists);
        Assert.Equal([CheckCode.OtherLists], await HintsAsync(await NextAsync("vier.json", TwoLists("spare_parts")))); // there is one that nobody has seen

        async Task<long> NextAsync(string name, byte[] content)
        {
            var one = await app.ReadAsync(person, name, content);
            await app.OrdersAsync(orders => orders.ChooseAsync(person, one.Id, saved.Profile));
            await app.WorkAsync("files");
            return one.Id;
        }

        async Task<IEnumerable<CheckCode>> HintsAsync(long id) => (await app.ResultAsync(person, id)).Run!.Reasons.Where(reason => reason.IsHint).Select(reason => reason.Code);
    }

    [DbFact]
    public async Task Choosing_a_list_in_the_workbench_decides_too()
    {
        var (person, target) = await BeginAsync(new CsvFormat());
        var delivery = await app.ReadAsync(person, "lindvogel.json", TwoLists());
        var (draft, _) = await app.WithAsync(sp => sp.GetRequiredService<ProfileStart>().BeginAsync(person, delivery.Id, "Lindvogel " + person.Id, target));
        await app.BenchAsync(service => service.ReadAsync(person, draft, 1, content => ProfileEdit.Read(content, new ReadOptions { List = "/accessories" }, null, null)));
        var view = await app.OutputAsync(person, draft);
        Assert.Equal(("accessories", true), (view.Others!.Read, view.Others.IsKnown));
        await app.BenchAsync(service => service.ReadAsync(person, draft, view.Draft.Revision, content => ProfileEdit.Read(content, new ReadOptions(), null, null)));
        Assert.False((await app.OutputAsync(person, draft)).Others!.IsKnown);
    }

    /// <summary>A file in Windows-1252 has no place for these letters, and afterwards it would be too late to say so.</summary>
    [DbFact]
    public async Task Letters_that_a_file_cannot_hold_are_named_before()
    {
        var (person, target) = await BeginAsync(new CsvFormat { Encoding = OutputEncoding.Windows1252 }, new JsonFormat());
        var draft = await app.BeginAsync(person, target, "Falkner " + person.Id, "sku;name;price\n1;Šroub Łódź €;2,00\n2;Säge;3,00\n");
        var view = await app.OutputAsync(person, draft);
        Assert.Equal("Łź", Assert.Single(view.Output!.Reasons, reason => reason.Code == CheckCode.ReplacedCharacters).Values[0]);
        Assert.Contains(view.Output.First!.Table!.Rows, row => row.Contains("Šroub Lódz €"));
        var saved = await app.SaveAsync(person, draft);
        await app.WorkAsync("files");
        var result = await app.ResultAsync(person, saved.Delivery!.Value);
        Assert.Contains(result.Written!.Reasons, reason => reason.Code == CheckCode.ReplacedCharacters);
        Assert.Equal("Łź", result.Files[0].ChangedCharacters);
        Assert.Null(result.Files[1].ChangedCharacters);

        await app.BenchAsync(async service => // without this file nothing is replaced
        {
            var again = (await app.OpenAsync(person, saved.Delivery.Value)).Id;
            var now = await app.OutputAsync(person, again);
            await service.SetOutputsAsync(person, again, now.Draft.Revision, [now.Output!.Outputs[1].Key]);
            Assert.DoesNotContain((await app.OutputAsync(person, again)).Output!.Reasons, reason => reason.Code == CheckCode.ReplacedCharacters);
        });
    }

    [DbFact]
    public async Task Names_that_the_engine_has_made_up_fit_nobody()
    {
        var (person, target) = await BeginAsync(new CsvFormat());
        await app.PutOutAsync(person, target, "Lindvogel " + person.Id, "L1;Lampe;1,00;5\nL2;Leuchte;2,00;6\nL3;Birne;3,00;7\n");
        var other = await app.ReadAsync(person, "liste.csv", Encoding.UTF8.GetBytes("4711;Zange;17;19,99\n4712;Hammer;12;29,99\n4713;Feile;5;9,99\n"));
        var choice = (await ChoiceAsync(person, other.Id))!;
        Assert.NotEmpty(choice.Profiles);
        Assert.Empty(choice.Likely);
    }

    [DbFact]
    public async Task When_two_profiles_fit_equally_well_only_the_name_of_the_file_decides()
    {
        var (person, target) = await BeginAsync(new CsvFormat());
        const string Same = "x_code;x_name;price\n1;A;1,00\n";
        await app.PutOutAsync(person, target, "Aaa Tannhof", Same);
        var pellin = await app.PutOutAsync(person, target, "Pellin Werkzeuge", Same);
        await app.WithDbAsync(db => db.Profiles.Where(x => x.Name == "Aaa Tannhof").ExecuteUpdateAsync(set => set.SetProperty(x => x.KnownColumns, new[] { "x_code", "x_name", "price" }).SetProperty(x => x.FileStem, "aaa tannhof")));
        var neutral = (await ChoiceAsync(person, (await app.ReadAsync(person, "preise-2027.csv", Encoding.UTF8.GetBytes(Same))).Id))!;
        Assert.Null(neutral.Best);
        Assert.Equal(["Aaa Tannhof", "Pellin Werkzeuge"], neutral.Likely.Select(one => one.Name).Order(StringComparer.Ordinal));
        Assert.Equal(pellin.Profile, (await app.ReadAsync(person, "pellin werkzeuge 2027-01.csv", Encoding.UTF8.GetBytes(Same))).ProfileId); // recognised, without a person

        using var browser = await app.BrowserAsync(person);
        var page = await browser.GetAsync($"/import/{neutral.Id}");
        Assert.Contains("Gleich gut passen: ", page.Text, StringComparison.Ordinal);
        Assert.Equal([""], page.Values("Profile").Distinct());
    }

    private Task<ProfileChoice?> ChoiceAsync(Person person, long delivery) => app.WithAsync(sp => sp.GetRequiredService<ProfileStart>().GetAsync(person, delivery));

    private static byte[] TwoLists(string second = "accessories") => Encoding.UTF8.GetBytes($$"""
        { "articles": [ { "sku": "1", "name": "Lampe", "price": 2.5 }, { "sku": "2", "name": "Leuchte", "price": 3 }, { "sku": "3", "name": "Birne", "price": 4 } ], "{{second}}": [ { "sku": "9", "name": "Kabel" }, { "sku": "10", "name": "Stecker" } ] }
        """);

    /// <summary>The price of the target may be empty.</summary>
    private Task OptionalAsync(string target) => app.WithDbAsync(async db =>
    {
        var one = await db.Targets.SingleAsync(x => x.Key == target);
        one.Fields = one.Fields with { Rows = [.. one.Fields.Rows.Select(row => row with { Field = row.Field with { Required = row.Field.Id == "sku" } })] };
        return await db.SaveChangesAsync();
    });

    private async Task<(Person Person, string Target)> BeginAsync(params OutputFormat[] formats) =>
        (await app.AddPersonAsync("Hint" + Guid.NewGuid().ToString("N")[..8], AppRole.Editor), await app.TargetAsync(formats));
}
