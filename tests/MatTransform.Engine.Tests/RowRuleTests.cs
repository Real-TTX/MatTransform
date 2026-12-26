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

    [Theory]
    [InlineData("100.10", "100.1 100.2")]
    [InlineData("100.1", "100.10 100.2")]
    public void Article_numbers_with_a_point_are_no_decimals(string value, string left)
    {
        using var table = Make.Csv("Nr;Name\n100.1;Rohr\n100.10;Bogen\n100.2;Muffe");
        var condition = new Condition("Nr", Comparison.Is, value);
        Assert.Equal(left.Split(' '), Make.Run(table, new Profile { RowRules = [new DropWhen(condition)] }).Rows().Select(row => row.Values[0].AsText()));
        Assert.Equal(left.Split(' '), Make.Run(table, new Profile { ResultRules = [new DropWhen(condition)] }).Rows().Select(row => row.Values[0].AsText()));
    }

    [Fact]
    public void A_price_is_the_same_with_and_without_its_zeros()
    {
        using var table = Make.Csv("Nr;Preis\nA1;12.50\nA2;12.95");
        var run = Make.Run(table, new Profile { RowRules = [new DropWhen(new Condition("Preis", Comparison.Is, "12.5"))] }, null, Make.Field("Nr"), Make.Field("Preis", FieldType.Money));
        Assert.Equal(["A2|12.95"], run.Lines());
    }

    [Fact]
    public void A_code_with_zeros_in_front_is_not_the_number()
    {
        using var table = Make.Json("""[{"nr":42,"n":"Rohr"},{"nr":"00042","n":"Bogen"}]""");
        Assert.Equal(["42|Rohr"], Make.Run(table, new Profile { RowRules = [new DropWhen(new Condition("nr", Comparison.Is, "00042"))] }).Lines());
    }

    /// <summary>1.450 may be one thousand four hundred and fifty, and 05/04/2026 a day in May. Neither makes a row vanish unless both meanings do.</summary>
    [Theory]
    [InlineData("Nr;Wert\nA1;1.450\nA2;0,99\nA3;980\nA4;99.90\nA5;12.50", FieldType.Money, Comparison.IsLess, "5", "A1 A3 A4 A5", true)]
    [InlineData("Nr;Wert\nA1;1.450\nA2;3.250\nA3;980", FieldType.Money, Comparison.IsGreater, "0", "", false)]
    [InlineData("Nr;Wert\nA1;1.450\nA2;3.250\nA3;980", FieldType.Money, Comparison.Is, "0", "A1 A2 A3", false)]
    [InlineData("Nr;Wert\nA1;05/04/2026\nA2;03/03/2026", FieldType.Date, Comparison.IsLess, "01.05.2026", "A1", true)]
    public void A_doubtful_value_makes_no_row_vanish(string text, FieldType type, Comparison comparison, string value, string left, bool named)
    {
        using var table = Make.Csv(text);
        var run = Make.Run(table, new Profile { RowRules = [new DropWhen(new Condition("Wert", comparison, value))] }, null, Make.Field("Nr"), Make.Field("Wert", type));
        Assert.Equal(left.Split(' ', StringSplitOptions.RemoveEmptyEntries), run.Rows().Where(row => !row.HeldBack).Select(row => row.Values[0].AsText()));
        Assert.Equal(named, run.Codes().Contains(ProblemCode.NotComparable));
    }

    [Fact]
    public void A_doubtful_field_makes_no_finished_row_vanish()
    {
        using var table = Make.Csv("Nr;Preis\nA1;1.450\nA2;2.99\nA3;980\nA4;99.90");
        TargetField[] fields = [Make.Field("Nr"), Make.Field("Preis", FieldType.Money)];
        var condition = new Condition("Preis", Comparison.IsLess, "5");
        var run = Make.Run(table, new Profile { ResultRules = [new DropWhen(condition)] }, null, fields);
        Assert.Equal(["A1|1.45", "A3|980", "A4|99.9"], run.Lines());
        Assert.Equal([ProblemCode.NumberUnsure, ProblemCode.NotComparable], run.Codes());

        // a report takes nothing away
        Assert.Equal(2, Make.Run(table, new Profile { ResultRules = [new ReportWhen(condition)] }, null, fields).Check().HitsOf(Stage.Result, 0));
    }

    [Theory]
    [InlineData("2026-12-31T23:00:00Z", Comparison.IsLess, "01.01.2027", false)]
    [InlineData("2027-01-01T08:30:00Z", Comparison.Is, "01.01.2027", true)]
    [InlineData("2026-12-31 08:30", Comparison.IsGreater, "31.12.2026", false)]
    [InlineData("2026-12-31 08:30", Comparison.IsGreater, "31.12.2026 08:00", true)]
    [InlineData(20261231, Comparison.IsLess, "01.01.2027", true)]
    [InlineData(20261231, Comparison.IsNot, "31.12.2026", false)]
    public void A_condition_reads_a_day_like_the_field_does(object cell, Comparison comparison, string value, bool holds)
    {
        using var table = Make.Json($$"""[{"ab":{{System.Text.Json.JsonSerializer.Serialize(cell)}}}]""");
        var run = Make.Run(table, new Profile { TimeZone = "Europe/Berlin", RowRules = [new DropWhen(new Condition("ab", comparison, value))] }, null, Make.Field("ab", FieldType.Date));
        Assert.Equal((holds ? 1 : 0, 0), (run.Check().Dropped, run.Codes().Length));
    }

    /// <summary>500 g are not more than 30 kg. Who types no unit means the number.</summary>
    [Theory]
    [InlineData("30 kg", "500_g 2_kg 12,50_€", 2)]
    [InlineData("30", "2_kg 12,50_€", 0)]
    [InlineData("10 EUR", "500_g 2_kg 45_KG.", 3)]
    public void Another_unit_cannot_be_compared(string value, string left, int named)
    {
        using var table = Make.Csv("Wert;x\n500 g;a\n2 kg;a\n45 KG.;a\n12,50 €;a");
        var run = Make.Run(table, new Profile { RowRules = [new DropWhen(new Condition("Wert", Comparison.IsGreater, value))] });
        Assert.Equal(left.Split(' '), run.Rows().Select(row => row.Values[0].AsText().Replace(' ', '_')));
        Assert.Equal(named, run.Check().Findings.Sum(finding => finding.Rows));
    }

    [Fact]
    public void A_cell_with_an_error_makes_no_row_vanish()
    {
        using var table = Make.Sheet([["Nr", "Land"], ["A1", "DE"], ["A2", new Make.Raw("t=\"e\"", "<v>#N/A</v>")], ["A3", new Make.Raw("", "<f>B2</f>")], ["A4", "AT"]]);
        Assert.Equal(("A1 A2 A3", 2), Kept(new KeepWhen(new Condition("Land", Comparison.Is, "DE"))));
        Assert.Equal(("A1 A2 A3", 2), Kept(new KeepWhen(new Condition("Land", Comparison.StartsWith, "D"))));
        Assert.Equal(("A1 A2 A3", 2), Kept(new DropWhen(new Condition("Land", Comparison.IsNot, "DE"))));

        // who asks for the error finds it
        Assert.Equal(("A1 A3 A4", 1), Kept(new DropWhen(new Condition("Land", Comparison.Is, "#N/A"))));

        (string Numbers, int Named) Kept(RowRule rule)
        {
            var run = Make.Run(table, new Profile { RowRules = [rule] }, null, Make.Field("Nr"));
            return (string.Join(' ', run.Lines()), run.Check().Findings.Sum(finding => finding.Rows));
        }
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

        using var units = Make.Csv("Nr;Preis;UVP\nA1;500 g;2 kg\nA2;3 kg;2 KG\nA3;9,00 €;12,00 EUR");
        Assert.Equal([(ProblemCode.NotComparable, 2), (ProblemCode.Reported, 3)], Make.Run(units, new Profile { RowRules = [rule] }).Check().Findings.Select(finding => (finding.Code, finding.FirstRows.Single())));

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
