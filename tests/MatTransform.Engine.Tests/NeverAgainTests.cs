using System.Text;
using System.Text.Json;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;
using MatTransform.Engine.Writing;

namespace MatTransform.Engine.Tests;

/// <summary>
/// Mistakes that tools of this kind make and that cost real money, because nobody sees them: a price that is a hundred times too high, a list that comes out
/// empty, a column that is not the one it seems to be. Each of them has its test here.
/// </summary>
public sealed class NeverAgainTests
{
    private static readonly TargetField[] Article = [Make.Field("Nr", required: true), Make.Field("Preis", FieldType.Money), Make.Field("Datum", FieldType.Date)];

    [Fact]
    public void One_wrong_cell_does_not_stop_the_list()
    {
        using var table = Make.Csv("Nr;Preis;Datum\nA1;5,00;01.02.2027\nA2;auf Anfrage;01.02.2027\n;7,00;01.02.2027\nA4;8,00;01.02.2027");
        var run = Make.Run(table, null, null, Article);
        var report = run.Check();
        Assert.Equal((4, 2, 2), (report.Read, report.Good, report.HeldBack));

        using var stream = new MemoryStream();
        var written = OutputWriter.Write(stream, new Output("x", new CsvFormat()) { AllOtherFields = true }, run.Fields, run.Rows());
        Assert.Equal(2, written.Rows);
        Assert.Equal("Nr;Preis;Datum\r\nA1;5,00;2027-02-01\r\nA4;8,00;2027-02-01\r\n", Encoding.UTF8.GetString(stream.ToArray()));
    }

    [Fact]
    public void A_date_that_cannot_be_read_is_reported_and_never_written()
    {
        using var table = Make.Csv("Nr;Preis;Datum\nA1;5,00;31.02.2027\nA2;5,00;bald\nA3;5,00;01.03.2027");
        var run = Make.Run(table, null, null, Article);
        var finding = Assert.Single(run.Check().Findings);
        Assert.Equal((ProblemCode.NotADate, "Datum", 2, "31.02.2027", true), (finding.Code, finding.FieldId, finding.Rows, finding.Example, finding.Blocks));
        Assert.Equal([2, 3], finding.FirstRows);
        Assert.DoesNotContain("bald", Make.Write(new JsonFormat(), table, Article), StringComparison.Ordinal);
    }

    [Fact]
    public void Two_tiers_in_the_file_do_not_fill_five_in_the_target()
    {
        string[] columns = ["Preis", "Staffel 1 Menge", "Staffel 1 Preis", "Staffel 2 Menge", "Staffel 2 Preis"];
        TargetField[] fields = [.. Enumerable.Range(1, 5).SelectMany(i => new[] { Make.Field($"Staffel {i}: Menge"), Make.Field($"Staffel {i}: Preis") })];
        var suggestions = MappingSuggester.Suggest(columns, fields, [new SameNameEntry()]);
        Assert.Equal(["Staffel 1: Menge", "Staffel 1: Preis", "Staffel 2: Menge", "Staffel 2: Preis"], suggestions.Select(suggestion => suggestion.FieldId));
    }

    [Theory]
    [InlineData("Herstellernummer", "Hersteller")]
    [InlineData("Hersteller", "Herstellernummer")]
    [InlineData("Hersteller-Nr.", "Hersteller")]
    [InlineData("Hersteller", "Hersteller-Nr.")]
    [InlineData("Hersteller Nummer", "Hersteller")]
    public void The_maker_is_not_the_number_of_the_maker(string column, string field) => Assert.Empty(MappingSuggester.Suggest([column], [Make.Field(field)], [new SameNameEntry()]));

    [Theory]
    [InlineData("1,00", "1", null)]
    [InlineData("12,0", "12", null)]
    [InlineData("1.234", "1234", ProblemCode.NumberUnsure)] // nothing in the file proves it
    [InlineData("2,5", "", ProblemCode.NotWhole)]
    public void One_point_zero_is_one_and_not_a_hundred(string cell, string expected, ProblemCode? problem)
    {
        var outcome = Make.One(FieldType.WholeNumber, cell);
        Assert.Equal((expected, problem), (outcome.Value.AsText(), outcome.Problem?.Code));
    }

    [Theory]
    [InlineData(FieldType.Number)]
    [InlineData(FieldType.Money)]
    public void A_thousand_is_not_one(FieldType type)
    {
        Assert.Equal(1234m, Make.One(type, "1.234").Value.Number);
        Assert.Equal(1234m, Make.One(type, "1.234", new ReadNumber(NumberStyle.German)).Value.Number);
    }

    [Fact]
    public void A_price_in_the_other_style_is_reported_and_not_multiplied()
    {
        using var table = Make.Csv("Nr;Preis\nA1;12,50\nA2;13,50\nA3;14.50");
        var finding = Assert.Single(Make.Run(table, null, null, Article[0], Article[1]).Check().Findings);
        Assert.Equal((ProblemCode.EnglishNumber, 1, "14.50"), (finding.Code, finding.Rows, finding.Example));
    }

    /// <summary>Forty blank lines behind the first one made the search for a web page try each of a million million ways. Every request that opens such a file would have hung.</summary>
    [Theory]
    [InlineData("<?xml version=\"1.0\"?>", "<list><item><sku>A1</sku></item><item><sku>A2</sku></item></list>")]
    [InlineData("<!-- prices -->", "<list><item><sku>A1</sku></item><item><sku>A2</sku></item></list>")]
    [InlineData("<?xml version=\"1.0\"?>", "Workbook")]
    [InlineData("", "sku\nA1\nA2")]
    public void Blank_lines_do_not_stop_the_reader(string first, string rest)
    {
        var bytes = Encoding.UTF8.GetBytes($"{first}{new string('\n', 40)}{rest}");
        AssertQuick(() => Record.Exception(() => FileKinds.Detect(new MemoryStream(bytes), "list.csv")));
        AssertQuick(() => Record.Exception(() => FileKinds.Detect(new MemoryStream(bytes), "list.xml")));
    }

    [Theory]
    [InlineData("12,50", "x")]
    [InlineData("12,50 EUR", "x")]
    [InlineData("12,50 EUR/", "x")]
    [InlineData("12,50 (", ")")]
    [InlineData("x", "12,50")]
    [InlineData("-", "12,50 x")]
    [InlineData("", "- 12,50 x")]
    public void A_thousand_blanks_in_a_cell_do_not_stop_the_reader(string first, string rest)
    {
        var cell = $"{first}{new string(' ', 1000)}{rest}";
        AssertQuick(() => Make.One(FieldType.Money, cell, new FirstNumber()));
        AssertQuick(() => Make.One(FieldType.Number, cell));
    }

    /// <summary>The first call is left out, because it is the one that compiles.</summary>
    private static void AssertQuick(Action work)
    {
        work();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        work();
        Assert.InRange(clock.ElapsedMilliseconds, 0, 100);
    }

    /// <summary>The recipe for German lists, on a cell or a whole file the supplier has written the other way.</summary>
    [Theory]
    [InlineData("1.249,50;12,50;1.250", "1249.5 12.5 1250", null)]
    [InlineData("1.249,50;12,50;14.90", "1249.5 12.5", ProblemCode.EnglishNumber)]
    [InlineData("1249.50;12.50;14.90", "1249.5 12.5 14.9", null)]
    public void Taking_the_points_away_makes_no_price_a_hundred_times_higher(string cells, string expected, ProblemCode? problem)
    {
        using var table = Make.Csv("v;w\n" + string.Concat(cells.Split(';').Select(cell => $"{cell};x\n")));
        foreach (Step[] steps in new Step[][] { [new RemoveText("."), new ReplaceText(",", ".")], [new ReplaceText(".", "")] })
        {
            var run = Make.Run(table, new Profile { Fields = [new("f", "v") { Steps = steps }] }, null, Make.Field("f", FieldType.Money));
            Assert.Equal(expected.Split(' '), run.Rows().Where(row => !row.HeldBack).Select(row => row.Values[0].AsText()));
            Assert.Equal(problem is null ? [] : [problem.Value], run.Codes());
        }
    }

    /// <summary>12,45 are two categories, 36,5 is a shoe and 1.10 a group. They do not say how prices are written, so 1,250 stays a doubt and no rule takes the row for a cheap one.</summary>
    [Theory]
    [InlineData("related_ids", "12,45")]
    [InlineData("sizes", "36,5")]
    [InlineData("Schuhgröße", "36,5")]
    [InlineData("name", "Rohr")]
    public void Ids_and_sizes_do_not_say_what_a_price_is(string name, string cell)
    {
        using var table = Make.Json($$"""[{"sku":"A1","price":"1,250","{{name}}":"{{cell}}"},{"sku":"A2","price":"980","{{name}}":"7"}]""");
        var profile = new Profile { RowRules = [new DropWhen(new Condition("price", Comparison.IsLess, "5"))] };
        var run = Make.Run(table, profile, null, Make.Field("sku"), Make.Field("price", FieldType.Money));
        Assert.Equal(["A1|1250", "A2|980"], run.Lines());
        Assert.Equal([ProblemCode.NotComparable, ProblemCode.NumberUnsure], run.Codes());
    }

    /// <summary>Who types 19 wants 19 % as well, and 0 pieces are 0. Without this the articles are gone and no one knows.</summary>
    [Theory]
    [InlineData("19", "A1 A2", 0)]
    [InlineData("19 %", "A1 A2", 0)]
    [InlineData("0", "A3 A4", 0)]
    [InlineData("10", "A5 A6", 1)] // ten pieces may be meant or not, so the row stays and is named
    [InlineData("10 Stück", "A5", 0)]
    [InlineData("7", "", 0)]
    public void A_number_without_its_unit_loses_no_row(string value, string kept, int named)
    {
        using var table = Make.Csv("Nr;Wert\nA1;19\nA2;19 %\nA3;0 Stk\nA4;0,00 €\nA5;10 Stk\nA6;10\nA7;20 kg");
        var run = Make.Run(table, new Profile { RowRules = [new KeepWhen(new Condition("Wert", Comparison.Is, value))] }, null, Make.Field("Nr"));
        Assert.Equal(kept.Split(' ', StringSplitOptions.RemoveEmptyEntries), run.Lines());
        Assert.Equal(named, run.Check().Findings.Where(finding => finding.Code == ProblemCode.NotComparable).Sum(finding => finding.Rows));
    }

    [Fact]
    public void No_rule_swaps_day_and_month()
    {
        Step[] steps = [new TidySpaces(), new ReadDate(DateStyle.DayFirst), new TidySpaces(), new WhenEmpty("01.01.2000")];
        Assert.Equal("2026-04-05", Make.One(FieldType.Date, " 05.04.2026", steps).Value.AsText());

        using var table = Make.Csv("v;w\n05.04.2026;x");
        var shared = new Profile { SharedForAllFields = true, SharedSteps = [new SharedStep("a", new ReadDate(DateStyle.DayFirst)), new SharedStep("b", new TidySpaces())], Fields = [new("d", "v")] };
        Assert.Equal(["2026-04-05"], Make.Run(table, shared, null, Make.Field("d", FieldType.Date)).Lines());

        using var excel = Make.File(Make.Excel(("a", false, [["v", "w"], [new DateTime(2026, 4, 5), "x"]])), "list.xlsx");
        Assert.Equal("2026-04-05", Make.One(Make.Field("d", FieldType.Date), excel, new TidySpaces(), new ReplaceText("0", "0")).Value.AsText());
    }

    [Fact]
    public void The_euro_survives()
    {
        using var table = Make.Csv("Nr;Preis\nA1;5,00 €", encoding: Make.Windows1252);
        Assert.Equal("5,00 €", table.Rows().Single().Cells[1].AsText());
    }

    [Fact]
    public void A_renamed_field_keeps_its_column()
    {
        using var table = Make.Csv("Nummer;x\nA1;y");
        var profile = new Profile { Fields = [new("f1", "Nummer")] };
        var before = new Transformation(table, [new("f1", "Bestellnummer", "sku", FieldType.Text)], profile);
        var after = new Transformation(table, [new("f1", "Artikelnummer", "article_no", FieldType.Text)], profile);
        Assert.Equal(["A1"], after.Lines());
        Assert.Equal(before.Lines(), after.Lines());
    }

    [Fact]
    public void A_missing_saved_rule_is_named_and_not_skipped()
    {
        using var table = Make.Csv("Nr;Preis\nA1;5,00\nA2;6,00");
        var profile = new Profile { RowRules = [new SavedRowRule("Nur Lagerware")], Fields = [new("Nr", "Nr"), new("Preis", "Preis") { Steps = [new SavedSteps("Aufschlag")] }] };
        var run = Make.Run(table, profile, null, Article[0], Article[1]);
        Assert.Equal(["Aufschlag", "Nur Lagerware"], run.MissingRules);
        var report = run.Check();
        Assert.Equal((0, 2), (report.Good, report.HeldBack));
        Assert.Equal(ProblemCode.RuleMissing, Assert.Single(report.Findings).Code);
    }

    [Fact]
    public void A_missing_column_is_named_and_leaves_no_row_out()
    {
        using var table = Make.Csv("Nr;Text\nA1;a\nA2;b");
        var profile = new Profile { RowRules = [new DropWhen(new Condition("Bestand", Comparison.IsEmpty)), new KeepWhen(new Condition("Land", Comparison.Is, "DE"))], Fields = [new("Nr", "Nr"), new("Preis", "EK") { Steps = [new WhenEmptyColumn("VK")] }] };
        var run = Make.Run(table, profile, null, Article[0], Article[1]);
        Assert.Equal(["Bestand", "EK", "Land", "VK"], run.MissingColumns);
        Assert.Equal(2, run.Lines().Length);
    }

    [Fact]
    public void An_unreadable_price_does_not_make_the_row_vanish()
    {
        using var table = Make.Csv("Nr;Preis\nA1;5,00\nA2;zwölf\nA3;");
        var run = Make.Run(table, new Profile { ResultRules = [new DropWhen(new Condition("Preis", Comparison.IsEmpty)), new KeepWhen(new Condition("Preis", Comparison.IsGreater, "0"))] }, null, Article[0], Article[1]);
        var report = run.Check();
        Assert.Equal((3, 1, 1, 1), (report.Read, report.Good, report.Dropped, report.HeldBack));
        Assert.Equal("zwölf", Assert.Single(report.Findings).Example);
    }

    /// <summary>An update with a single article once gave its tiers as articles: 10 and 50 pieces were the numbers, and both rows looked good.</summary>
    [Fact]
    public void The_quantity_of_a_tier_is_no_article_number()
    {
        using var table = Make.Xml("<export><artikel><Nr>4711</Nr><Preis>12.50</Preis><staffel><Nr>10</Nr><Preis>11.00</Preis></staffel><staffel><Nr>50</Nr><Preis>9.90</Preis></staffel></artikel></export>");
        Assert.Equal(["4711|12.5"], Make.Run(table, null, null, Make.Field("Nr", required: true), Make.Field("Preis", FieldType.Money)).Lines());
    }

    /// <summary>A price list with a number and a name at its top once was one article, and all its prices were the tiers. The one row looked good.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(40)]
    public void A_price_list_with_a_name_is_not_one_article(int articles)
    {
        var prices = string.Join(',', Enumerable.Range(1, articles).Select(i => $$"""{"id":{{i}},"name":"Lampe {{i}}","price":{{i}}.5}"""));
        using var table = Make.Json($$"""{"id":7,"name":"Händler","currency":"EUR","prices":[{{prices}}]}""");
        Assert.Equal(("prices", articles), (table.List, table.RowCount));
        Assert.Equal("1|Lampe 1|1.5", table.Lines()[0]);
    }

    /// <summary>One article with two net prices once put all prices of the file into numbered columns, net and gross as they came.</summary>
    [Fact]
    public void Gross_never_stands_among_the_net_prices()
    {
        using var table = Make.Xml("""<l><a><price type="net">10</price><price type="gross">12</price></a><a><price type="gross">24</price></a><a><price type="net">7</price><price type="net">6</price></a></l>""");
        Assert.Equal(["10", "", "7"], Make.Run(table, null, null, Make.Field("price (net)", FieldType.Money)).Lines());
    }

    /// <summary>In "Muffe; matt" the price stands where the group belongs. No row below may take it over, and the group before it is just as wrong.</summary>
    [Fact]
    public void A_line_with_too_many_cells_gives_nothing_to_the_rows_below()
    {
        using var table = Make.Csv("Nr;Name;Preis;Gruppe\nA1;Rohr;8,00;Rohre\nA2;Bogen;9,00;\nA3;Muffe; matt;5,00;Muffen\nA4;Muffe rot;5,20;\nA5;Muffe blau;5,30;\nA6;Kappe;3,00;Kappen\nA7;Kappe rot;3,10;");
        TargetField[] fields = [Make.Field("Nr"), Make.Field("Preis", FieldType.Money), Make.Field("Gruppe")];
        var run = Make.Run(table, new Profile { RowRules = [new FillFromAbove("Gruppe")] }, null, fields);
        Assert.Equal(["A1|8|Rohre", "A2|9|Rohre", "A6|3|Kappen", "A7|3.1|Kappen"], run.Rows().Where(row => !row.HeldBack).Select(row => string.Join('|', row.Values.Select(value => value.AsText()))));
        Assert.Equal([5, 6], Assert.Single(run.Check().Findings, finding => finding.Code == ProblemCode.UnknownAbove).FirstRows);
    }

    /// <summary>What a rule sees in such a line stands in the wrong column. The line is held back and named, and it pushes no good one out.</summary>
    [Fact]
    public void No_rule_looks_at_a_line_with_too_many_cells()
    {
        using var table = Make.Csv("Nr;Name;Preis;Land\nA1;Rohr;1,00;DE\nA2;Rohr; lang;2,00;DE\nA2;Rohr lang;2,00;DE\nA3;Bogen;3,00;DE\nA3;Bogen; rot;3,00;DE");
        RowRule[] rules =
        [
            new KeepWhen(new Condition("Land", Comparison.Is, "DE")), new DropWhen(new Condition("Land", Comparison.IsNot, "DE")),
            new DropRepeated("Nr", Occurrence.First), new DropRepeated("Nr", Occurrence.Last),
        ];
        foreach (var profile in rules.SelectMany(rule => new[] { new Profile { RowRules = [rule] }, new Profile { ResultRules = [rule] } }))
        {
            var run = Make.Run(table, profile);
            Assert.Equal([2, 4, 5], run.Rows().Where(row => !row.HeldBack).Select(row => row.Number));
            Assert.Equal([3, 6], Assert.Single(run.Check().Findings, finding => finding.Blocks).FirstRows); // the blank in front of what was cut off is a hint
        }
    }

    [Fact]
    public void Limits_say_which_one_was_broken()
    {
        var tax = Make.Field("Steuer", FieldType.WholeNumber) with { Minimum = 0, Maximum = 100 };
        Assert.Equal(new Problem(ProblemCode.AboveMaximum, "190", 100), Make.One(tax, "190").Problem);
        Assert.Equal(new Problem(ProblemCode.BelowMinimum, "-1", 0), Make.One(tax, "-1").Problem);
    }

    /// <summary>A small file once ended the whole program: every element inside another one took a piece of the stack.</summary>
    [Fact]
    public void A_template_inside_itself_a_thousand_times_is_refused()
    {
        var deep = string.Concat(Enumerable.Repeat("<a>", 5000)) + string.Concat(Enumerable.Repeat("</a>", 5000));
        Assert.Equal(OutputProblem.TooDeep, Refused(new XmlFormat { Template = deep }));
        Assert.Equal(OutputProblem.TooDeep, Refused(new XmlFormat { Path = string.Concat(Enumerable.Repeat("a/", 5000)) }));
        Assert.Equal(OutputProblem.TemplateInvalid, Refused(new JsonFormat { Template = new string('[', 5000) + new string(']', 5000) }));
    }

    /// <summary>Half of an emoji is valid JSON and no text.</summary>
    [Theory]
    [InlineData("""{"title":"\ud800","items":[]}""")]
    [InlineData("""{"\ud800":1,"items":[]}""")]
    [InlineData("""{"a":[{"b":"\udc00"}],"items":[]}""")]
    public void A_template_with_half_a_character_is_refused(string template)
    {
        Assert.Equal(OutputProblem.TemplateInvalid, Refused(new JsonFormat { Template = template }));
        Assert.Equal(OutputProblem.TemplateInvalid, Refused(new JsonFormat { Template = template, Path = "items" }));
    }

    /// <summary>Two steps once made a text of 12 million characters out of one with 49, in every row.</summary>
    [Fact]
    public void No_step_blows_up_a_text()
    {
        var twice = new ReplaceText("a", new string('a', 500));
        var outcome = Make.One(FieldType.Text, new string('a', 49), twice, twice);
        Assert.Equal((ProblemCode.TooLong, Value.Empty), (outcome.Problem?.Code, outcome.Value));
        Assert.Equal(500, Make.One(FieldType.Text, "a", twice).Value.AsText().Length);

        var whole = new string('a', 120_000);
        Assert.Equal(whole, Make.One(FieldType.Text, whole, new TidySpaces()).Value.AsText()); // it came like this
    }

    /// <summary>What is stored as a number means another choice as soon as somebody adds one, and 99 means none.</summary>
    [Theory]
    [InlineData("99")]
    [InlineData("1")]
    [InlineData("\"1\"")]
    [InlineData("\"99\"")]
    [InlineData("\"dividedBy, plusPercent\"")]
    public void A_choice_is_stored_as_a_word(string choice) =>
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Step>($$"""{"step":"calculate","by":2,"calculation":{{choice}} }""", Profile.Json));

    private static OutputProblem Refused(OutputFormat format) => Assert.Throws<OutputException>(() => Make.Write(format, Make.Csv("Nr;Name\nA1;Rohr"))).Problem;
}
