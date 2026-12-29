using System.Text;
using MatTransform.Core.Bench;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;
using MatTransform.Tests.Support;

namespace MatTransform.Tests.Core.Bench;

/// <summary>What the rules for whole rows do, counted while everything else is counted, and what they lack.</summary>
public sealed class RuleTallyTests
{
    static RuleTallyTests() => AllTexts.Load();

    private const string List = "Nr;Gruppe;EK;UVP;M1;P1;M2;P2\n1;Zangen;5,00;9,00;50;4,00;10;4,50\n2;;;9,00;;;;\n1;;6,00;4,00;10;5,00;50;4,00\n3;Hämmer;x;1,00;;;;\n4;;7,00;8,00;;;;\n3;;8,00;9,00;;;;\n";

    private static readonly TargetField[] Fields =
    [
        new("nr", "Nummer", "nr", FieldType.Text) { Required = true }, new("group", "Gruppe", "group", FieldType.Text), new("price", "Preis", "price", FieldType.Money) { Required = true }, new("list", "UVP", "list", FieldType.Money),
        new("q1", "Menge 1", "q1", FieldType.WholeNumber), new("p1", "Preis 1", "p1", FieldType.Money), new("q2", "Menge 2", "q2", FieldType.WholeNumber), new("p2", "Preis 2", "p2", FieldType.Money),
    ];

    private static readonly Profile Plain = new() { Fields = [.. Fields.Zip(["Nr", "Gruppe", "EK", "UVP", "M1", "P1", "M2", "P2"], (field, column) => new FieldMapping(field.Id, column))] };

    private static readonly Profile Ruled = Plain with
    {
        RowRules = [new FillFromAbove("Gruppe"), new DropWhen(new Condition("EK", Comparison.IsEmpty)), new ReportWhen(new Condition("Nr", Comparison.Is, "4")), new KeepWhen(new Condition("Nr", Comparison.IsNot, "99"))],
        ResultRules = [new SortTiers([new Tier("q1", "p1"), new Tier("q2", "p2")]), new DropRepeated("nr", Occurrence.Last), new ReportHigher(["price"], "list"), new SavedRowRule("cheap")],
    };

    [Fact]
    public void Each_rule_is_counted_as_the_engine_counts_it()
    {
        using var table = Open();
        var input = Input(Ruled, new DropWhen(new Condition("price", Comparison.IsGreater, "7,5")));
        var report = new RunReport();
        var good = input.On(table).Rows(report).Count(row => !row.HeldBack);
        var tally = Tallying.Run(table, input, table.Rows());
        Assert.Equal((report.Read, good, report.HeldBack, report.Dropped), (tally.Read, tally.Good, tally.HeldBack, tally.Dropped));
        foreach (var (stage, count) in new[] { (Stage.Rows, Ruled.RowRules.Count), (Stage.Result, Ruled.ResultRules.Count) })
        {
            Assert.Equal(Enumerable.Range(0, count).Select(rule => report.HitsOf(stage, rule)), Enumerable.Range(0, count).Select(rule => tally.Of(new RulePlace(stage, rule))?.Rows ?? 0));
        }

        Assert.Equal([(0, 4, 0), (1, 1, 1), (2, 1, 0), (3, 0, 0)], Of(tally, Stage.Rows)); // the last one has seen rows and left them alone
        Assert.Equal([(0, 1, 0), (1, 1, 1), (2, 1, 0), (3, 1, 1)], Of(tally, Stage.Result));
        Assert.Equal((1, 2, 3), (tally.DroppedBy(Stage.Rows), tally.DroppedBy(Stage.Result), tally.Dropped));
        Assert.Equal((new RulePlace(Stage.Rows, 1), new RulePlace(Stage.Result, 1), new RulePlace(Stage.Result, 3)), (tally.Left[3], tally.Left[2], tally.Left[7]));

        static IEnumerable<(int, int, int)> Of(Tally tally, Stage stage) => tally.Rules.Where(rule => rule.Stage == stage).Select(rule => (rule.Rule, rule.Rows, rule.Dropped));
    }

    /// <summary>These rows stand on the page before anything is counted, so each of them has to say that it is left out.</summary>
    [Fact]
    public void Every_row_of_the_first_look_that_is_left_out_is_remembered()
    {
        using var table = SourceTable.Open(new MemoryStream(Encoding.UTF8.GetBytes("Nr;EK\n" + string.Concat(Enumerable.Range(1, 400).Select(row => $"{row};5,00\n")))), "list.csv");
        var tally = Tallying.Run(table, Input(Plain with { RowRules = [new DropWhen(new Condition("Nr", Comparison.IsNot, "400"))] }), table.Rows());
        Assert.Equal(399, tally.Dropped);
        Assert.Equal(Enumerable.Range(2, Tallying.FirstLook), tally.Left.Keys.Order());
    }

    [Fact]
    public void A_row_that_a_rule_leaves_out_is_no_error()
    {
        using var table = Open();
        Assert.Equal((4, 2, 0), Counts(Plain, table));
        Assert.Equal((4, 1, 1), Counts(Plain with { RowRules = [new DropWhen(new Condition("EK", Comparison.IsEmpty))] }, table));

        static (int, int, int) Counts(Profile profile, SourceTable table)
        {
            var tally = Tallying.Run(table, Input(profile), table.Rows());
            return (tally.Good, tally.HeldBack, tally.Dropped);
        }
    }

    [Fact]
    public void The_rows_of_a_rule_are_kept_as_the_file_has_them_and_as_the_rule_leaves_them()
    {
        using var table = Open();
        var kept = new Dictionary<int, (string, string)>();
        Tallying.Run(table, Input(Ruled, new DropWhen(new Condition("price", Comparison.IsGreater, "7,5"))), table.Rows(), (row, filled) => kept[row.Number] = (row.Cells[1].AsText(), filled.Cells[1].AsText()));
        Assert.Equal(("", "Zangen"), kept[3]); // left out by the next rule
        Assert.Equal(("", "Hämmer"), kept[6]);
    }

    [Fact]
    public void A_rule_that_cannot_run_is_named_and_says_why()
    {
        var profile = Ruled with { RowRules = [new DropWhen(new Condition("Weg", Comparison.IsEmpty)), new FillFromAbove("Fort") { Off = true }], ResultRules = [new DropRepeated("gone", Occurrence.Last), new SavedRowRule("cheap"), new SavedRowRule("lost"), new FillFromAbove("nr")] };
        var input = Input(profile, new ReportWhen(new Condition("price", Comparison.Contains))) with { GoneRuleFields = new Dictionary<string, string> { ["gone"] = "Farbe" }, RuleNames = new Dictionary<string, string> { ["lost"] = "Alt" } };
        Assert.Equal(
        [
            new RuleLack(RuleFault.ColumnMissing, new RulePlace(Stage.Rows, 0), "Weg"), new RuleLack(RuleFault.FieldGone, new RulePlace(Stage.Result, 0), "Farbe"), new RuleLack(RuleFault.Idle, new RulePlace(Stage.Result, 1)),
            new RuleLack(RuleFault.RuleGone, new RulePlace(Stage.Result, 2), "Alt"), new RuleLack(RuleFault.Idle, new RulePlace(Stage.Result, 3)),
        ], RuleLack.Of(input, ["weg", "Fort"]));
        Assert.True(input.IsIdle());
        Assert.False(Input(Ruled, new DropWhen(new Condition("price", Comparison.IsEmpty))).IsIdle());
    }

    /// <summary>The app says before a run which rules do nothing, and the engine says it afterwards.</summary>
    [Fact]
    public void The_app_and_the_engine_agree_on_what_does_nothing()
    {
        RowRule[] rules =
        [
            .. Enum.GetValues<Comparison>().SelectMany(comparison => new RowRule[] { new DropWhen(new Condition("nr", comparison)), new KeepWhen(new Condition("nr", comparison, " ")), new ReportWhen(new Condition("nr", comparison, "1")) }),
            new ReportHigher([], "list"), new ReportHigher(["price"], "list"), new SortTiers([]), new SortTiers([new Tier("q1", "p1"), new Tier("q2", "p2")]), new FillFromAbove("nr"), new DropRepeated("nr", Occurrence.First),
        ];
        using var table = Open();
        foreach (var stage in new[] { RuleStage.Rows, RuleStage.Result })
        {
            foreach (var rule in rules.Where(rule => stage == RuleStage.Result || rule is not (ReportHigher { Of.Count: > 0 } or SortTiers { Tiers.Count: > 0 })))
            {
                var profile = stage == RuleStage.Rows ? Plain with { RowRules = [rule] } : Plain with { ResultRules = [rule] };
                Assert.True(Input(profile).On(table).IdleRules.Count > 0 == rule.IsIdle(stage), $"{stage}: {rule}");
            }
        }
    }

    private static RunInput Input(Profile profile, RowRule? saved = null) =>
        new(profile, Fields, saved is null ? new Dictionary<string, RuleContent>() : new Dictionary<string, RuleContent> { ["cheap"] = new(Row: saved) }, new Dictionary<string, string>(), [], []);

    private static SourceTable Open() => SourceTable.Open(new MemoryStream(Encoding.UTF8.GetBytes(List)), "list.csv");
}
