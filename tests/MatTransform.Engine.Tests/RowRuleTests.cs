using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Tests;

public sealed class RowRuleTests
{
    private const string List = "Nr;Gruppe;Preis\nA1;Ordner;5,00\nA2;;12,50\n;Zwischentitel;\nA1;Locher;1.249,00\nA3;;auf Anfrage";

    [Theory]
    [InlineData("Nr", Comparison.IsEmpty, "", "Zwischentitel")]
    [InlineData("Nr", Comparison.IsNotEmpty, "", "A1 A2 A1 A3")]
    [InlineData("Nr", Comparison.Is, "a1", "A1 A1")]
    [InlineData("Nr", Comparison.IsNot, "A1", "A2 Zwischentitel A3")]
    [InlineData("Gruppe", Comparison.Contains, "TITEL", "Zwischentitel")]
    [InlineData("Gruppe", Comparison.StartsWith, "lo", "A1")]
    [InlineData("Gruppe", Comparison.Contains, "", "")]
    public void Conditions(string column, Comparison comparison, string value, string hit)
    {
        using var table = Make.Csv(List);
        var condition = new Condition(column, comparison, value);
        var kept = Make.Run(table, new Profile { RowRules = [new KeepWhen(condition)] }).Lines();
        Assert.Equal(hit.Split(' ', StringSplitOptions.RemoveEmptyEntries), kept.Select(line => line.Split('|')).Select(cells => cells[0].Length > 0 ? cells[0] : cells[1]));
        Assert.Equal(5 - kept.Length, Make.Run(table, new Profile { RowRules = [new DropWhen(condition)] }).Lines().Length);
    }

    /// <summary>A price nobody can read is neither greater nor smaller. Without this the row would be gone and no one would know.</summary>
    [Theory]
    [InlineData(Comparison.IsGreater, "12", "A2 A1 A3", "A1 Zwischentitel A3")]
    [InlineData(Comparison.IsGreater, "12.5", "A1 A3", "A1 A2 Zwischentitel A3")]
    [InlineData(Comparison.IsLess, "12,5", "A1 A3", "A2 Zwischentitel A1 A3")]
    public void What_cannot_be_compared_stays_and_is_named(Comparison comparison, string value, string kept, string left)
    {
        using var table = Make.Csv(List);
        var condition = new Condition("Preis", comparison, value);
        Check(new KeepWhen(condition), kept);
        Check(new DropWhen(condition), left);

        void Check(RowRule rule, string expected)
        {
            var run = Make.Run(table, new Profile { RowRules = [rule] });
            Assert.Equal(expected.Split(' '), run.Rows().Select(row => row.Values[0].IsBlank ? row.Values[1].AsText() : row.Values[0].AsText()));
            var finding = Assert.Single(run.Check().Findings);
            Assert.Equal((ProblemCode.NotComparable, Stage.Rows, 0, "auf Anfrage", false), (finding.Code, finding.Stage, finding.Rule!.Value, finding.Example, finding.Blocks));
            Assert.Equal(5 - expected.Split(' ').Length, run.Check().HitsOf(Stage.Rows, 0));
        }
    }

    [Theory]
    [InlineData("0", "A1 A4 A5")]
    [InlineData("0,00", "A1 A4 A5")]
    [InlineData("12.5", "A2 A3 A4 A5")]
    [InlineData("815", "A1 A2 A3 A4 A5")]
    [InlineData("0815", "A1 A2 A3 A4")]
    public void The_same_number_may_be_written_in_two_ways(string value, string left)
    {
        using var table = Make.Csv("Nr;Preis\nA1;12,50\nA2;0,00\nA3;0\nA4;5,00\nA5;0815");
        Assert.Equal(left.Split(' '), Make.Run(table, new Profile { RowRules = [new DropWhen(new Condition("Preis", Comparison.Is, value))] }).Rows().Select(row => row.Values[0].AsText()));
    }

    [Fact]
    public void The_same_day_may_be_written_in_two_ways()
    {
        using var table = Make.Csv("Nr;ab\nA1;1.2.27\nA2;2027-02-01\nA3;02.02.2027");
        Assert.Equal(["A1|1.2.27", "A2|2027-02-01"], Make.Run(table, new Profile { RowRules = [new KeepWhen(new Condition("ab", Comparison.Is, "01.02.2027"))] }).Lines());
    }

    [Fact]
    public void Rules_for_finished_rows_read_texts_like_the_column_does()
    {
        using var json = Make.Json("""[{"Nr":"A1","W":0.125},{"Nr":"A2","W":250}]""");
        Assert.Equal(["A1|0.125"], Make.Run(json, new Profile { ResultRules = [new DropWhen(new Condition("W", Comparison.IsGreater, "100"))] }).Lines());
        using var csv = Make.Csv("Nr,Price\nA1,12.50\nA2,8.90\nA3,1");
        Assert.Equal(["A1|12.50", "A2|8.90"], Make.Run(csv, new Profile { ResultRules = [new KeepWhen(new Condition("Price", Comparison.IsGreater, "5"))] }).Lines());
    }

    [Fact]
    public void A_row_with_an_error_does_not_push_out_the_good_one()
    {
        TargetField[] fields = [Make.Field("Nr"), Make.Field("Preis", FieldType.Money)];
        using var table = Make.Csv("Nr;Preis\nA1;auf Anfrage\nA1;12,50\nA2;5,00\nA2;auf Anfrage");
        foreach (var keep in new[] { Occurrence.First, Occurrence.Last })
        {
            var run = Make.Run(table, new Profile { ResultRules = [new DropRepeated("Nr", keep)] }, null, fields);
            Assert.Equal(["A1|12.5", "A2|5"], run.Rows().Where(row => !row.HeldBack).Select(row => string.Join('|', row.Values.Select(value => value.AsText()))));
            Assert.Equal((0, 2), (run.Check().Dropped, run.Check().HeldBack));
        }
    }

    [Fact]
    public void A_price_above_the_other_is_found_in_every_kind_of_file()
    {
        var rule = new ReportHigher(["Preis"], "UVP");
        using var csv = Make.Csv("Nr;Preis;UVP\nA1;15,00;12,00\nA2;9,00;12,00\nA3;auf Anfrage;12,00");
        Assert.Equal([ProblemCode.NotComparable, ProblemCode.Reported], Codes(new Profile { RowRules = [rule] }));
        Assert.Equal([ProblemCode.NotComparable, ProblemCode.Reported], Codes(new Profile { ResultRules = [rule] }));

        ProblemCode[] Codes(Profile profile) => [.. Make.Run(csv, profile).Codes().OrderBy(code => code.ToString(), StringComparer.Ordinal)];
    }

    [Fact]
    public void Tiers_are_sorted_when_they_are_texts_and_the_hints_move_along()
    {
        using var texts = Make.Csv("a2;p2;a3;p3\n100;1,00;10;2,00\n100;1,00;viele;2,00");
        var rule = new SortTiers([new("a2", "p2"), new("a3", "p3")]);
        var run = Make.Run(texts, new Profile { ResultRules = [rule] });
        Assert.Equal(["10|2,00|100|1,00", "100|1,00|viele|2,00"], run.Lines());
        Assert.Equal([ProblemCode.NotComparable], run.Codes());

        using var gaps = Make.Csv("Nr;m1;p1;m2;p2\nA;;;10;2,0055");
        TargetField[] fields = [Make.Field("Nr"), Make.Field("m1", FieldType.WholeNumber), Make.Field("p1", FieldType.Money, required: true), Make.Field("m2", FieldType.WholeNumber), Make.Field("p2", FieldType.Money)];
        var row = Make.Run(gaps, new Profile { ResultRules = [new SortTiers([new("m1", "p1"), new("m2", "p2")])] }, null, fields).Rows().Single();
        Assert.False(row.HeldBack);
        Assert.Equal(("p1", ProblemCode.Rounded), (row.Problems.Single().FieldId, row.Problems.Single().Problem.Code));
    }

    [Fact]
    public void The_way_of_a_value_ends_with_what_goes_out()
    {
        using var table = Make.Csv("Nr;m1;p1;m2;p2\nA;100;1,00;10;2,00");
        TargetField[] fields = [Make.Field("Nr"), Make.Field("m1", FieldType.WholeNumber), Make.Field("p1", FieldType.Money), Make.Field("m2", FieldType.WholeNumber), Make.Field("p2", FieldType.Money)];
        var run = Make.Run(table, new Profile { ResultRules = [new SortTiers([new("m1", "p1"), new("m2", "p2")])] }, null, fields);
        var trace = run.Trace(run.Rows().Single(), "p1");
        Assert.Equal(("1", "2"), (trace.Result.Value.AsText(), trace.Final.AsText()));
    }

    [Fact]
    public void A_rule_that_can_do_nothing_is_named()
    {
        using var table = Make.Csv("Nr;Preis\nA1;1,00\n;2,00");
        var library = new RuleLibrary { Rows = new Dictionary<string, RowRule> { ["x"] = new FillFromAbove("Nr"), ["aus"] = new DropWhen(new Condition("Nr", Comparison.Is, "A1")) { Off = true } } };
        var run = Make.Run(table, new Profile { RowRules = [new SortTiers([new("Nr", "Preis")]), new SavedRowRule("aus")], ResultRules = [new SavedRowRule("x"), new FillFromAbove("Nr")] }, library);
        Assert.Equal([new RulePlace(Stage.Rows, 0), new RulePlace(Stage.Result, 0), new RulePlace(Stage.Result, 1)], run.IdleRules);

        // a saved rule that is switched off stays off
        Assert.Equal(["A1|1,00", "|2,00"], run.Lines());
    }

    [Fact]
    public void Conditions_compare_dates_and_units()
    {
        using var table = Make.Csv("Nr;ab;Gewicht\n1;31.12.2026;310 g\n2;01.02.2027;1.200 g");
        Assert.Equal(["2|01.02.2027|1.200 g"], Make.Run(table, new Profile { RowRules = [new KeepWhen(new Condition("ab", Comparison.IsGreater, "01.01.2027"))] }).Lines());
        Assert.Equal(["2|01.02.2027|1.200 g"], Make.Run(table, new Profile { RowRules = [new KeepWhen(new Condition("Gewicht", Comparison.IsGreater, "500"))] }).Lines());
    }

    [Theory]
    [InlineData(Occurrence.First, new[] { "A1|Ordner|5,00", "A2||12,50", "|Zwischentitel|", "A3||auf Anfrage" })]
    [InlineData(Occurrence.Last, new[] { "A2||12,50", "|Zwischentitel|", "A1|Locher|1.249,00", "A3||auf Anfrage" })]
    public void One_number_one_row(Occurrence keep, string[] expected)
    {
        using var table = Make.Csv(List);
        var run = Make.Run(table, new Profile { RowRules = [new DropRepeated("Nr", keep)] });
        Assert.Equal(expected, run.Lines());
        Assert.Equal(expected, run.Lines());
        Assert.Equal(1, run.Check().HitsOf(Stage.Rows, 0));
    }

    [Fact]
    public void The_last_row_is_the_last_one_that_other_rules_have_left()
    {
        using var table = Make.Csv("Nr;Preis;Land\nA1;1;DE\nA1;2;DE\nA1;3;AT");
        var profile = new Profile { RowRules = [new KeepWhen(new Condition("Land", Comparison.Is, "DE")), new DropRepeated("Nr", Occurrence.Last)], ResultRules = [new DropRepeated("Nr", Occurrence.Last)] };
        Assert.Equal(["A1|2|DE"], Make.Run(table, profile).Lines());
    }

    [Fact]
    public void Empty_cells_take_the_value_above()
    {
        using var table = Make.Csv(List);
        var run = Make.Run(table, new Profile { RowRules = [new FillFromAbove("Gruppe")] });
        Assert.Equal(["Ordner", "Ordner", "Zwischentitel", "Locher", "Locher"], run.Rows().Select(row => row.Values[1].AsText()));
        Assert.Equal(2, run.Check().HitsOf(Stage.Rows, 0));
    }

    [Fact]
    public void Rules_run_in_their_order()
    {
        using var table = Make.Csv(List);
        var drop = new DropWhen(new Condition("Nr", Comparison.IsEmpty));
        var fill = new FillFromAbove("Gruppe");
        Assert.Equal("Locher", Make.Run(table, new Profile { RowRules = [drop, fill] }).Rows().Last().Values[1].AsText());
        Assert.Equal(["Ordner", "Ordner", "Locher", "Locher"], Make.Run(table, new Profile { RowRules = [fill, drop] }).Rows().Select(row => row.Values[1].AsText()));
    }

    [Fact]
    public void Tiers_are_sorted_and_nothing_gets_lost()
    {
        using var table = Make.Csv("a2;p2;a3;p3;a4;p4\n50;9;10;11;;\n;7;;;20;8\n1;3;2;2;3;1");
        TargetField[] fields = [.. table.Columns.Select(column => Make.Field(column.Name, column.Name[0] == 'a' ? FieldType.WholeNumber : FieldType.Money))];
        var run = Make.Run(table, new Profile { ResultRules = [new SortTiers([new("a2", "p2"), new("a3", "p3"), new("a4", "p4")])] }, null, fields);
        Assert.Equal(["10|11|50|9||", "20|8||7||", "1|3|2|2|3|1"], run.Lines());
        Assert.Equal(2, run.Check().HitsOf(Stage.Result, 0));
    }

    [Fact]
    public void Hints_let_the_row_go_out()
    {
        using var table = Make.Csv("Nr;Preis;UVP;Staffel\nA1;5;9;4\nA2;10;9;8\nA3;5;;6");
        TargetField[] fields = [Make.Field("Nr"), Make.Field("Preis", FieldType.Money), Make.Field("UVP", FieldType.Money), Make.Field("Staffel", FieldType.Money)];
        var run = Make.Run(table, new Profile { ResultRules = [new ReportHigher(["Preis"], "UVP"), new ReportHigher(["Staffel"], "Preis"), new ReportWhen(new Condition("UVP", Comparison.IsEmpty))] }, null, fields);
        var report = run.Check();
        Assert.Equal((3, 3, 0), (report.Read, report.Good, report.HeldBack));
        Assert.Equal([(0, 1, 2), (1, 1, 3), (2, 1, 3)], report.Findings.OrderBy(finding => finding.Rule).Select(finding => (finding.Rule!.Value, finding.Rows, finding.FirstRows[0] - 1)));
        Assert.All(report.Findings, finding => Assert.False(finding.Blocks));
    }

    [Fact]
    public void A_rule_that_is_off_does_nothing()
    {
        using var table = Make.Csv(List);
        Assert.Equal(5, Make.Run(table, new Profile { RowRules = [new DropWhen(new Condition("Nr", Comparison.IsNotEmpty)) { Off = true }] }).Lines().Length);
    }

    [Fact]
    public void A_saved_rule_works_by_its_name()
    {
        using var table = Make.Csv(List);
        var library = new RuleLibrary { Rows = new Dictionary<string, RowRule> { ["Ohne Nummer"] = new DropWhen(new Condition("Nr", Comparison.IsEmpty)) } };
        Assert.Equal(4, Make.Run(table, new Profile { RowRules = [new SavedRowRule("Ohne Nummer")] }, library).Lines().Length);
    }
}
