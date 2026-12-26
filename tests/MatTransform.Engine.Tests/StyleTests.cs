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

    /// <summary>Who writes 99.9 would write 1.45 and not 1.450. Weights with three places are what they seem to be.</summary>
    [Theory]
    [InlineData("1.450;2.190;99.9;49.95", "1.45 2.19 99.9 49.95", true)]
    [InlineData("12,5;8,25;1,125;2,375", "12.5 8.25 1.125 2.375", false)]
    [InlineData("12,5;8,25;1,450;0,125", "12.5 8.25 1.45 0.125", false)]
    public void A_thousand_beside_prices_without_their_zeros_is_a_doubt(string cells, string expected, bool unsure)
    {
        using var table = Make.Csv("Wert;x\n" + string.Concat(cells.Split(';').Select(cell => $"{cell};a\n")));
        var run = Make.Run(table, null, null, Make.Field("Wert", FieldType.Number));
        Assert.Equal(expected.Split(' '), run.Lines());
        Assert.Equal(unsure ? [ProblemCode.NumberUnsure] : [], run.Codes());
    }

    /// <summary>What stands around a number does not hide how the column writes it, and what stays open is said.</summary>
    [Theory]
    [InlineData("1.250,- €", "980,- €", "1250", null)]
    [InlineData("1.250 €/Stück", "12,50 €/Stück", "1250", null)]
    [InlineData("1.250 €/Stück", "980 €/Stück", "1.25", ProblemCode.NumberUnsure)]
    [InlineData("1.249,00 € je Stück", "12,50 € je Stück", "1249", null)]
    public void Units_do_not_hide_the_style_of_a_column(string first, string second, string expected, ProblemCode? problem)
    {
        using var table = Make.Json($$"""[{"v":"{{first}}"},{"v":"{{second}}"}]""");
        foreach (Step[] steps in new Step[][] { [new FirstNumber()], [new RemoveText(" €"), new RemoveText("/Stück"), new RemoveText("je Stück"), new ReplaceText(",-", "")] })
        {
            var outcome = Make.One(Make.Field("f", FieldType.Money), table, steps);
            Assert.Equal((expected, problem), (outcome.Value.AsText(), outcome.Problem?.Code));
        }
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

        // nobody uses the numbers of the maker, and they still have no say
        using var maker = Make.Csv("Nr;Herst.-Nr.;Preis\nA1;4711.01;1.450\nA2;4711.02;2.190");
        Assert.Equal(["A1|1450", "A2|2190"], Make.Run(maker, null, null, Make.Field("Nr"), Make.Field("Preis", FieldType.Money)).Lines());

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

    [Theory]
    [InlineData("Nr;Bestand;Preis\nA1;1.000;10,90\nA2;2.500;8,50")]
    [InlineData("Nr;Bestand;Preis\nA1;1,000;$10.90\nA2;2,500;$8.50")]
    [InlineData("Nr;Bestand;Price\nA1;1,000;10.90\nA2;2,500;8.50")]
    [InlineData("Nr;Bestand;Warenwert\nA1;1.000;10,90 €\nA2;2.500;8,50 €")]
    public void Prices_no_number_is_made_of_prove_how_the_file_writes(string text)
    {
        using var table = Make.Csv(text);
        TargetField[] fields = [Make.Field("Nr"), Make.Field("Bestand", FieldType.WholeNumber)];
        foreach (var run in new[] { Make.Run(table, null, null, fields), Make.Run(table, null, null, [.. fields, Make.Field("Preis")]) })
        {
            Assert.Equal(["1000", "2500"], run.Rows().Select(row => row.Values[1].AsText()));
            Assert.Empty(run.Codes());
        }

        // versions and lists of numbers look like prices, so they decide and prove nothing
        foreach (var other in new[] { "Nr;Bestand;Version\nA1;1,000;10.90\nA2;2,500;8.50", "Nr;Bestand;passt zu\nA1;1.000;12,45\nA2;2.500;7,12" })
        {
            using var versions = Make.Csv(other);
            var unsure = Make.Run(versions, null, null, fields);
            Assert.Equal(["A1|1000", "A2|2500"], unsure.Lines());
            Assert.Equal([ProblemCode.NumberUnsure], unsure.Codes());
        }
    }

    /// <summary>Nobody has one and a quarter pieces, so a field for whole numbers knows what 1.250 is. 5.000 may be the five of a program that writes three places.</summary>
    [Theory]
    [InlineData("Nr;Preis;Bestand\nA1;12,50;1.250\nA2;9,90;5.000", "1250 5000", null)]
    [InlineData("Nr;Warengruppe;Bestand\nA1;1.10;1.250\nA2;2.20;980", "1250 980", ProblemCode.NumberUnsure)]
    [InlineData("Nr;Version;Bestand\nA1;1.10;1.250\nA2;2.20;980", "1250 980", ProblemCode.NumberUnsure)]
    [InlineData("Nr;Name;Bestand\nA1;Rohr;1,250\nA2;Bogen;80", "1250 80", ProblemCode.NumberUnsure)]
    [InlineData("Nr;Version;Bestand\nA1;1.10;5.000\nA2;2.20;12.000", "5 12", ProblemCode.NumberUnsure)]
    [InlineData("Nr;Preis;Bestand\nA1;12.50;1.250\nA2;9.90;80", " 80", ProblemCode.NotWhole)] // the prices leave no doubt
    public void A_whole_number_decides_itself_unless_the_file_knows_better(string text, string expected, ProblemCode? problem)
    {
        using var table = Make.Csv(text);
        var run = Make.Run(table, null, null, Make.Field("Bestand", FieldType.WholeNumber));
        Assert.Equal(expected.Split(' '), run.Lines());
        Assert.Equal(problem is null ? [] : [problem.Value], run.Codes());
    }

    [Fact]
    public void A_weight_that_becomes_whole_in_a_step_is_none_in_the_file()
    {
        using var table = Make.Json("""[{"kg":"1.250"},{"kg":"2.750"}]""");
        var profile = new Profile { Fields = [new("kg", "kg") { Steps = [new Calculate(Calculation.Times, 1000)] }] };
        Assert.Equal(["1250", "2750"], Make.Run(table, profile, null, Make.Field("kg", FieldType.WholeNumber)).Lines());
    }

    /// <summary>The unit is gone when the price goes out, so one in another currency or for another number of pieces is named. Metres among pieces are an ordinary list.</summary>
    [Theory]
    [InlineData("12,50 €;14,00 CHF;11,00 €", "14,00 CHF")]
    [InlineData("14 CHF;12 €;15 CHF", "12 €")]
    [InlineData("12,50 €/Stk;95,00 €/100 Stk;11,00 €", "95,00 €/100 Stk")]
    [InlineData("95,00 €/100 Stk;80,00 €/100 Stk;8,50 €/Stk", "8,50 €/Stk")]
    [InlineData("0,89 €/m;4,20 €/Stk;95,00 €/100 m;5,10 €/Stk;1,40 €/Rolle", "95,00 €/100 m")]
    [InlineData("0,89 €/m;4,20 €/Stk;3,20 €/m;5,10 €/Stk;1,40 €/Rolle;2,60 €/Stk", null)]
    [InlineData("12,50 €;3,20 €/m;11,00 €", null)]
    [InlineData("12,50 €;EUR 11,00;13,00 Euro;14,00;9 €/Stück", null)]
    [InlineData("95,00 €/100 Stk;80,00 €/100;8,50 € / 100 St.", null)]
    [InlineData("12,50 €/m;14,00 €;11,00 €/m", null)]
    [InlineData("310 g;1,2 kg;500 g", null)]
    public void A_price_in_another_currency_or_for_more_pieces_is_named(string cells, string? other)
    {
        using var table = Make.Csv("v;w\n" + string.Concat(cells.Split(';').Select(cell => $"{cell};x\n")));
        var report = Make.Run(table, new Profile { Fields = [new("f", "v") { Steps = [new FirstNumber()] }] }, null, Make.Field("f", FieldType.Number)).Check();
        Assert.Equal(cells.Split(';').Length, report.Good);
        Assert.Equal(other is null ? [] : [(ProblemCode.OtherUnit, 1, other)], report.Findings.Select(finding => (finding.Code, finding.Rows, finding.Example)));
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
        Assert.Empty(front.Codes());
        var behind = Make.Run(table, new Profile { Fields = [new("f", "v") { Steps = [new AppendColumn("w", " "), new FirstNumber()] }] }, null, Make.Field("f", FieldType.Number));
        Assert.Equal(["1.125", "12.5"], behind.Lines());
        Assert.Empty(behind.Codes());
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

    /// <summary>Midnight is how programs write a day without a time, so it is that day everywhere.</summary>
    [Theory]
    [InlineData("2026-12-31T00:00:00Z", "America/New_York", FieldType.Date, "2026-12-31", null)]
    [InlineData("2026-12-31T00:00:00Z", "America/New_York", FieldType.DateTime, "2026-12-30 19:00:00", null)]
    [InlineData("2026-12-31T00:00:00+01:00", null, FieldType.Date, "2026-12-31", null)]
    [InlineData("2026-12-31T18:00:00-05:00", null, FieldType.Date, "2026-12-31", ProblemCode.TimeZoneIgnored)]
    [InlineData("2026-12-31T18:00:00-05:00", "Europe/Berlin", FieldType.Date, "2027-01-01", null)]
    public void Times_with_a_zone_of_their_own(string cell, string? zone, FieldType type, string expected, ProblemCode? problem)
    {
        using var table = Make.Json($$"""[{"ab":"{{cell}}"}]""");
        var row = Make.Run(table, new Profile { TimeZone = zone }, null, Make.Field("ab", type)).Rows().Single();
        Assert.Equal((expected, problem), (row.Values[0].AsText(), row.Problems.SingleOrDefault()?.Problem.Code));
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

        // a doubt about the number does not hide that it was rounded as well
        using var unsure = Make.Csv("Nr;Preis\nA1;12,505\nA2;1,00");
        Assert.Equal([ProblemCode.NumberUnsure, ProblemCode.Rounded], Make.Run(unsure, null, null, fields).Codes());

        // who rounds or calculates on purpose needs no hint
        Assert.Null(Make.One(FieldType.Money, "0,0345", new RoundTo(2)).Problem);
        Assert.Null(Make.One(FieldType.Money, "9,99", new Calculate(Calculation.PlusPercent, 19)).Problem);

        // a step that leaves the number as it is has calculated nothing
        Assert.Equal(ProblemCode.Rounded, Make.One(FieldType.Money, "0,0345", new KeepBetween(0, 100)).Problem?.Code);
        Assert.Equal(ProblemCode.Rounded, Make.One(FieldType.Money, "0,0345", new RoundTo(4)).Problem?.Code);
    }

    [Fact]
    public void A_price_that_a_step_rounds_to_nothing_does_not_go_out()
    {
        Step[] steps = [new Calculate(Calculation.DividedBy, 100), new RoundTo(2)];
        Assert.Equal(new Problem(ProblemCode.RoundsToZero, "0.0045"), Make.One(FieldType.Money, "0,45", steps).Problem);

        // a number of pieces may be nothing, and a step behind may have put something in its place
        Assert.Equal(new Outcome(Value.Of(0m)), Make.One(FieldType.WholeNumber, "0,4", new RoundTo(0)));
        Assert.Equal(new Outcome(Value.Of(0.01m)), Make.One(FieldType.Money, "0,45", [.. steps, new KeepBetween(0.01m, null)]));
        Assert.Equal(new Outcome(Value.Empty), Make.One(FieldType.Money, "0,45", [.. steps, new EmptyWhen("0")]));
    }

    [Fact]
    public void No_is_not_a_price_of_zero()
    {
        using var table = Make.Json("""[{"nr":"A1","sale":9.9},{"nr":"A2","sale":false}]""");
        Assert.Equal([ProblemCode.NotANumber], Make.Run(table, null, null, Make.Field("nr"), Make.Field("sale", FieldType.Money)).Codes());
    }
}
