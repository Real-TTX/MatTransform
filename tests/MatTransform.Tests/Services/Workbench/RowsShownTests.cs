using MatTransform.Core.Accounts;
using MatTransform.Core.Bench;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Core.Rules;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;
using MatTransform.Engine.Writing;
using MatTransform.Tests.Support;

namespace MatTransform.Tests.Services.Workbench;

/// <summary>Beside the rules stand rows of the file. What they say about a row is what happens to it when all rows go by.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class RowsShownTests(TestApp app) : IClassFixture<TestApp>
{
    private static readonly DropWhen NoPrice = new(new Condition("price", Comparison.IsEmpty));

    private static string Row(string sku, string name = "A", string price = "1,00", string pack = "") => $"{sku};{name};;{price};;{pack};;\n";

    /// <param name="count">How many rows there are.</param>
    /// <param name="row">Makes a row from its place.</param>
    private static string List(int count, Func<int, string?> row) => string.Concat(Enumerable.Range(1, count).Select(at => row(at) ?? Row("N" + at)));

    [DbFact]
    public async Task Each_kind_of_row_can_be_looked_at_alone_and_in_the_order_of_the_file()
    {
        var (person, draft) = await app.BeginEveryAsync(Row("1") + Row("2", price: "") + Row("3", price: "viele") + Row("4", pack: "0") + Row("5", price: "9,00") + Row("6", pack: "0", price: "") + Row("7", pack: "0"));
        await AddAsync(person, draft, RuleStage.Rows, new ReportWhen(new Condition("price", Comparison.Is, "9")));
        await AddAsync(person, draft, RuleStage.Rows, new DropWhen(new Condition("pack", Comparison.Is, "0")));
        await AddAsync(person, draft, RuleStage.Result, new DropWhen(new Condition("sku", Comparison.Is, "1")));

        var part = await PartAsync(person, draft, RowShow.All, BenchStation.Rows);
        Assert.Equal([(RowShow.All, 7), (RowShow.Left, 3), (RowShow.Notes, 1)], part.Counts.Select(one => (one.Show, one.Rows)));
        Assert.Equal(["2", "3", "4", "5", "6", "7", "8"], Numbers(part));
        Assert.Equal(["sku", "name", "price", "pack"], part.Columns.Take(4).Select(column => column.Name)); // the article first, then what the rules speak of
        Assert.Equal(["5", "7", "8"], Numbers(await PartAsync(person, draft, RowShow.Left, BenchStation.Rows)));
        Assert.Equal(["6"], Numbers(await PartAsync(person, draft, RowShow.Notes, BenchStation.Rows)));

        part = await PartAsync(person, draft, RowShow.All, BenchStation.Result);
        Assert.Equal([(RowShow.All, 4), (RowShow.Left, 1), (RowShow.Notes, 2), (RowShow.Errors, 1)], part.Counts.Select(one => (one.Show, one.Rows)));
        Assert.Equal(["2", "3", "4", "6"], Numbers(part));
        Assert.Equal(["2"], Numbers(await PartAsync(person, draft, RowShow.Left, BenchStation.Result)));
        Assert.Equal(["4"], Numbers(await PartAsync(person, draft, RowShow.Errors, BenchStation.Result)));
        var notes = (await PartAsync(person, draft, RowShow.Notes, BenchStation.Result)).Rows;
        Assert.Equal([(3, ProblemCode.Missing, "price", null), (6, ProblemCode.Reported, null, 0)], notes.Select(row => (row.Number, row.Notes[0].Problem.Code, row.Notes[0].Field?.Id, row.Notes[0].Rule)));

        // when the last of them is gone, all are shown and the address says so
        await app.ChangeAsync(person, draft, content => RuleEdit.Switch(content, RuleStage.Result, StepKeys.Of(content.Profile.ResultRules)[0]));
        var view = await app.CountedAsync(person, draft, new BenchPlace(BenchStation.Result).With(RowShow.Left));
        Assert.Equal((RowShow.All, null), (view.RowRules!.Show, view.Place.Shape));
    }

    /// <summary>The text of the second row was cut at a delimiter: no field has an error of its own, and still it does not go out.</summary>
    [DbFact]
    public async Task A_row_that_is_wrong_as_a_whole_does_not_stay()
    {
        var (person, draft) = await app.BeginEveryAsync("1;A;;1,00;1;1;;ja\n2;B 1;2;;13,50;1;1;;ja\n3;C;;3,00;1;1;;ja\n");
        var part = await PartAsync(person, draft, RowShow.All, BenchStation.Result);
        Assert.Equal([(2, false), (3, true), (4, false)], part.Rows.Select(row => (row.Number, row.IsWrong)));
    }

    [DbFact]
    public async Task Many_columns_can_all_be_looked_at()
    {
        var names = string.Join(';', Enumerable.Range(1, 90).Select(at => "Extra " + at));
        var person = await app.AddPersonAsync("Wide" + Guid.NewGuid().ToString("N")[..8], AppRole.Editor);
        var draft = await app.BeginAsync(person, await app.TargetAsync(new CsvFormat()), "Pellin " + person.Id, $"{names};sku;name;gtin;price\n{new string(';', 90)}1;A;;1,00\n");
        await AddAsync(person, draft, RuleStage.Rows, new DropWhen(new Condition("Extra 80", Comparison.IsNotEmpty)));
        var part = (await app.CountedAsync(person, draft, new BenchPlace(BenchStation.Rows))).RowRules!;
        Assert.Equal((60, 34, "sku", "name", "Extra 80", "Extra 1"), (part.Columns.Count, part.More, part.Columns[0].Name, part.Columns[1].Name, part.Columns[2].Name, part.Columns[3].Name));
        part = (await app.CountedAsync(person, draft, new BenchPlace(BenchStation.Rows, IsWide: true))).RowRules!;
        Assert.Equal((94, 0, true), (part.Columns.Count, part.More, part.IsWide));
    }

    /// <summary>Only the first rows that a rule leaves out are remembered. Another rule may name one of the others.</summary>
    [DbFact]
    public async Task A_row_far_below_is_left_out_although_nobody_has_remembered_it()
    {
        var (person, draft) = await app.BeginEveryAsync(List(400, at => at is <= 30 or 350 ? Row("N" + at, at == 350 ? "Zange" : "A", price: "") : null));
        await AddAsync(person, draft, RuleStage.Rows, new ReportWhen(new Condition("name", Comparison.Is, "Zange")));
        await AddAsync(person, draft, RuleStage.Rows, NoPrice);
        var row = Assert.Single((await PartAsync(person, draft, RowShow.All, BenchStation.Rows)).Rows, row => row.Number == 351);
        Assert.Equal(new RulePlace(Stage.Rows, 1), row.Left);
    }

    /// <summary>
    /// Row 6 has the same number as the one far below. That one goes because of its name, but the row that throws it out is not here: so with the few rows that are here it seems to stay and to
    /// throw out row 6. The count of all rows knows better.
    /// </summary>
    [DbFact]
    public async Task A_row_at_the_top_stays_when_the_count_says_so()
    {
        var (person, draft) = await app.BeginEveryAsync(List(400, at => at switch { 5 => Row("X", "Hammer"), 300 => Row("X", "Zange"), 350 => Row("Y", "Zange"), _ => Row("N" + at, "Teil " + at) }));
        await AddAsync(person, draft, RuleStage.Rows, new DropRepeated("name", Occurrence.Last));
        await AddAsync(person, draft, RuleStage.Rows, new DropRepeated("sku", Occurrence.Last));
        var part = await PartAsync(person, draft, RowShow.All, BenchStation.Rows);
        Assert.Equal([301], part.Rows.Where(row => row.Left is not null).Select(row => row.Number));
        Assert.Contains(part.Rows, row => row.Number == 6);
    }

    /// <summary>The numbers of the rules before the change say nothing about the rules after it.</summary>
    [DbFact]
    public async Task Old_numbers_are_not_taken_for_those_of_another_rule()
    {
        var (person, draft) = await app.BeginEveryAsync(List(60_000, at => at is > 30_000 and < 30_006 ? Row("N" + at, "Zange") : at == 40_000 ? Row("N" + at, "Feile") : null));
        await AddAsync(person, draft, RuleStage.Result, new ReportWhen(new Condition("name", Comparison.Is, "Zange")));
        await AddAsync(person, draft, RuleStage.Result, new ReportWhen(new Condition("name", Comparison.Is, "Feile")));
        Assert.Equal([5, 1], (await app.OutputAsync(person, draft)).Output!.Findings.Where(finding => finding.Rule is not null).Select(finding => finding.Rows));
        await app.ChangeAsync(person, draft, content => RuleEdit.Remove(content, RuleStage.Result, StepKeys.Of(content.Profile.ResultRules)[0]));

        var view = await app.BenchAsync(service => service.ViewAsync(person, draft, new BenchPlace(BenchStation.Output)));
        Assert.True(view is { IsCounting: true, Count.Tally: not null }, "The count was faster than the page.");
        Assert.DoesNotContain(view.Output!.Findings, finding => finding.Rule is not null);
        Assert.Equal(1, Assert.Single((await app.OutputAsync(person, draft)).Output!.Findings, finding => finding.Rule is not null).Rows);
    }

    [DbFact]
    public async Task Each_rule_says_how_many_rows_it_could_not_compare()
    {
        var (person, draft) = await app.BeginEveryAsync(Row("1", price: "viele") + Row("2", price: "mehrere") + Row("3", pack: "ein Karton") + Row("4"));
        await AddAsync(person, draft, RuleStage.Rows, new DropWhen(new Condition("price", Comparison.IsGreater, "100")));
        await AddAsync(person, draft, RuleStage.Rows, new DropWhen(new Condition("pack", Comparison.IsGreater, "100")));
        Assert.Equal([2, 1], (await PartAsync(person, draft, RowShow.All, BenchStation.Rows)).Rules.Select(rule => rule.Unsure));
    }

    private static IEnumerable<string> Numbers(RulesPart part) => part.Rows.Select(row => row.Number.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private async Task<RulesPart> PartAsync(Person person, long draft, RowShow show, BenchStation station) => (await app.CountedAsync(person, draft, new BenchPlace(station).With(show))).RowRules!;

    private Task AddAsync(Person person, long draft, RuleStage stage, RowRule rule) => app.ChangeAsync(person, draft, content => RuleEdit.Add(content, stage, rule, out _));
}
