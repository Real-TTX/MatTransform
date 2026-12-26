using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Tests;

/// <summary>1.450 is a price or a thousandth of one, and 05/04/2026 is one of two days. How a column writes is decided once, for all of it, and doubts are said aloud.</summary>
public sealed class StyleTests
{
    [Theory]
    [InlineData("Nr;Preis\nA1;12,50\nA2;0.125", ProblemCode.EnglishNumber)]
    [InlineData("Nr;Preis\nA1;12.50\nA2;3.90\nA3;0,125", ProblemCode.GermanNumber)]
    public void Zero_point_something_is_never_a_thousand(string text, ProblemCode expected) =>
        Assert.Equal(expected, Assert.Single(Make.Run(Make.Csv(text), null, null, Make.Field("Nr"), Make.Field("Preis", FieldType.Number)).Check().Findings).Code);

    [Fact]
    public void Weights_below_one_prove_their_style()
    {
        using var table = Make.Csv("Nr;Preis;Gewicht\nA1;12,50;0.500\nA2;13,90;0.250");
        Assert.Equal(["A1|12.5|0.5", "A2|13.9|0.25"], Make.Run(table, null, null, Make.Field("Nr"), Make.Field("Preis", FieldType.Money), Make.Field("Gewicht", FieldType.Number)).Lines());
        Assert.Equal("0.125", Make.One(FieldType.Number, "", new WhenEmpty("0.125")).Value.AsText());
    }

    [Fact]
    public void One_strange_cell_does_not_divide_the_others_by_a_thousand()
    {
        using var table = Make.Csv("Nr;Preis\nA1;1.450\nA2;2.190\nA3;980\nA4;99.90");
        var run = Make.Run(table, null, null, Make.Field("Nr"), Make.Field("Preis", FieldType.Money));
        Assert.Contains(ProblemCode.NumberUnsure, run.Codes());
        var row = run.Rows().First();
        Assert.Equal((ProblemCode.NumberUnsure, "1.450", false), (row.Problems[0].Problem.Code, row.Problems[0].Problem.Found, row.HeldBack));
    }

    [Fact]
    public void A_mixed_column_says_so()
    {
        using var table = Make.Csv("Nr;Preis;ab\nA1;12.50;13/01/2026\nA2;8.90;01/13/2026\nA3;12,50;05/04/2026\nA4;1.234;14/01/2026");
        Assert.True(table.Columns[1].Style.NumbersMixed);
        Assert.True(table.Columns[2].Style.DatesMixed);
        var run = Make.Run(table, null, null, Make.Field("Nr"), Make.Field("Preis", FieldType.Money), Make.Field("ab", FieldType.Date));
        var rows = run.Rows().ToList();
        Assert.Contains(rows[2].Problems, problem => problem is { FieldId: "ab", Problem.Code: ProblemCode.DateUnsure });
        Assert.Contains(rows[3].Problems, problem => problem is { FieldId: "Preis", Problem.Code: ProblemCode.NumberUnsure });
    }

    [Fact]
    public void Two_lists_put_together_are_mixed_however_long_the_first_one_is()
    {
        var rows = string.Concat(Enumerable.Range(1, 300).Select(i => $"A{i};12,50;13/01/2026\n"));
        using var table = Make.Csv($"Nr;Preis;ab\n{rows}B1;14.50;05/13/2026\nB2;1.450;05/04/2026");
        Assert.True(table.Columns[1].Style.NumbersMixed);
        Assert.True(table.Columns[2].Style.DatesMixed);
    }

    [Fact]
    public void Article_numbers_and_sizes_have_no_say_about_prices()
    {
        using var first = Make.Csv("Art.-Nr.;Preis;Mindestmenge\n4711.01;12,50;1.000\n4711.02;13;500");
        Assert.Equal(["4711.01|12.5|1000", "4711.02|13|500"], Make.Run(first, null, null, Make.Field("Art.-Nr."), Make.Field("Preis", FieldType.Money), Make.Field("Mindestmenge", FieldType.WholeNumber)).Lines());

        using var second = Make.Csv("Art.-Nr.;Preis\n4711.01;980\n4711.02;1.450");
        Assert.Equal(["4711.01|980", "4711.02|1450"], Make.Run(second, null, null, Make.Field("Art.-Nr."), Make.Field("Preis", FieldType.Money)).Lines());

        using var third = Make.Csv("Nr;Maße;ab\nA1;10/20/15;05/04/2026\nA2;11/21/16;06/04/2026");
        Assert.Equal(["A1|10/20/15|2026-04-05", "A2|11/21/16|2026-04-06"], Make.Run(third, null, null, Make.Field("Nr"), Make.Field("Maße"), Make.Field("ab", FieldType.Date)).Lines());
    }

    [Fact]
    public void A_column_without_a_proof_follows_the_other_prices()
    {
        using var table = Make.Csv("Nr;EK;VK\nA1;12.50;1,450\nA2;13.50;2,190");
        TargetField[] fields = [Make.Field("Nr"), Make.Field("EK", FieldType.Money), Make.Field("VK", FieldType.Money)];
        Assert.Equal(["A1|12.5|1450", "A2|13.5|2190"], Make.Run(table, null, null, fields).Lines());
        Assert.Equal(NumberStyle.English, table.Columns[2].Style.Numbers);
    }

    [Fact]
    public void The_profile_can_fix_both_styles()
    {
        using var table = Make.Csv("Nr;Preis;ab\nA1;1.450;05/04/2026\nA2;1.250;06/04/2026");
        TargetField[] fields = [Make.Field("Nr"), Make.Field("Preis", FieldType.Number), Make.Field("ab", FieldType.Date)];
        Assert.Equal(["A1|1450|2026-04-05", "A2|1250|2026-04-06"], Make.Run(table, null, null, fields).Lines());
        Assert.Equal(["A1|1.45|2026-05-04", "A2|1.25|2026-06-04"], Make.Run(table, new Profile { Numbers = NumberStyle.English, Dates = DateStyle.MonthFirst }, null, fields).Lines());

        // what the user has decided needs no hint any more
        Assert.Empty(Make.Run(table, new Profile { Numbers = NumberStyle.German, Dates = DateStyle.DayFirst }, null, fields).Codes());
        Assert.Equal([ProblemCode.DateUnsure, ProblemCode.NumberUnsure], Make.Run(table, null, null, fields).Codes().Order(Comparer<ProblemCode>.Create((a, b) => string.CompareOrdinal(a.ToString(), b.ToString()))));
    }

    [Fact]
    public void Json_and_xml_write_like_programs_do()
    {
        Assert.Equal(NumberStyle.English, Make.Json("""[{"a":"1.450"},{"a":"2.190"}]""").Columns[0].Style.Numbers);
        Assert.Equal(NumberStyle.English, Make.Xml("<l><e><a>1.450</a></e><e><a>2.190</a></e></l>").Columns[0].Style.Numbers);
        Assert.Equal(NumberStyle.German, Make.Csv("a;b\n1.450;x\n2.190;y").Columns[0].Style.Numbers);
        Assert.Equal(NumberStyle.German, Make.Xml("<l><e><a>12,50</a></e><e><a>2.190</a></e></l>").Columns[0].Style.Numbers);
    }

    [Theory]
    [InlineData("1 250,50 €", "1250.5")]
    [InlineData("1\u00A0250,50 €", "1250.5")]
    [InlineData("12,50- €", "-12.5")]
    [InlineData("- 12,50 €", "-12.5")]
    [InlineData("€-5,00", "-5")]
    [InlineData("-12,50 €", "-12.5")]
    [InlineData("LV-10", "10")]
    [InlineData("2-3 Tage", "2")]
    [InlineData("ca. 12,50 € je Stück", "12.5")]
    public void The_first_number_is_the_whole_number(string cell, string expected) => Assert.Equal(expected, Make.One(FieldType.Money, cell, new FirstNumber()).Value.AsText());

    [Fact]
    public void Two_numbers_or_one_is_not_guessed() => Assert.Equal(ProblemCode.NumberUnclear, Make.One(FieldType.Number, "10 500 ml", new FirstNumber()).Problem?.Code);

    [Fact]
    public void A_number_from_Excel_stays_the_same_behind_a_text()
    {
        using var table = Make.Sheet([["v", "w"], [1.125, "Stk"], [12.5, "Stk"]]);
        var front = Make.Run(table, new Profile { Fields = [new("f", "v") { Steps = [new PutInFront("-")] }] }, null, Make.Field("f", FieldType.Number));
        Assert.Equal(["-1.125", "-12.5"], front.Lines());
        var behind = Make.Run(table, new Profile { Fields = [new("f", "v") { Steps = [new AppendColumn("w", " "), new FirstNumber()] }] }, null, Make.Field("f", FieldType.Number));
        Assert.Equal(["1.125", "12.5"], behind.Lines());
    }

    [Fact]
    public void Dates_as_a_number_are_dates()
    {
        Assert.Equal(["2026-04-05"], Make.Run(Make.Json("""[{"ab":20260405}]"""), null, null, Make.Field("ab", FieldType.Date)).Lines());
        using var table = Make.Sheet([["ab", "x"], [20270102, "a"]]);
        Assert.Equal(["2027-01-02"], Make.Run(table, new Profile { Fields = [new("ab", "ab") { Steps = [new ReadDate(DateStyle.DayFirst)] }] }, null, Make.Field("ab", FieldType.Date)).Lines());
    }

    [Fact]
    public void A_moment_in_London_is_another_day_in_Berlin()
    {
        using var table = Make.Json("""[{"ab":"2026-12-31T23:00:00Z"}]""");
        var run = Make.Run(table, null, null, Make.Field("ab", FieldType.Date));
        Assert.Equal(["2026-12-31"], run.Lines());
        Assert.Equal([ProblemCode.TimeZoneIgnored], run.Codes());

        var berlin = Make.Run(table, new Profile { TimeZone = "Europe/Berlin" }, null, Make.Field("ab", FieldType.Date));
        Assert.Equal(["2027-01-01"], berlin.Lines());
        Assert.Empty(berlin.Codes());
        Assert.Throws<TimeZoneNotFoundException>(() => Make.Run(table, new Profile { TimeZone = "Mars/Olympus" }));
    }

    [Fact]
    public void Prices_are_not_rounded_in_silence()
    {
        using var table = Make.Csv("Nr;Preis\nA1;0,0045\nA2;0,0345\nA3;1,00");
        var fields = new[] { Make.Field("Nr"), Make.Field("Preis", FieldType.Money) };
        var rows = Make.Run(table, null, null, fields).Rows().ToList();
        Assert.Equal((ProblemCode.RoundsToZero, true), (rows[0].Problems.Single().Problem.Code, rows[0].HeldBack));
        Assert.Equal((ProblemCode.Rounded, "0.0345", false), (rows[1].Problems.Single().Problem.Code, rows[1].Problems.Single().Problem.Found, rows[1].HeldBack));
        Assert.Empty(rows[2].Problems);

        // who rounds or calculates on purpose needs no hint
        Assert.Null(Make.One(FieldType.Money, "0,0345", new RoundTo(2)).Problem);
        Assert.Null(Make.One(FieldType.Money, "9,99", new Calculate(Calculation.PlusPercent, 19)).Problem);
    }

    [Fact]
    public void No_is_not_a_price_of_zero()
    {
        using var table = Make.Json("""[{"nr":"A1","sale":9.9},{"nr":"A2","sale":false}]""");
        Assert.Equal([ProblemCode.NotANumber], Make.Run(table, null, null, Make.Field("nr"), Make.Field("sale", FieldType.Money)).Codes());
    }
}
