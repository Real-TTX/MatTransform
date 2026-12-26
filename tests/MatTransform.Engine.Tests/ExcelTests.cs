using System.Text;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Tests;

public sealed class ExcelTests
{
    private static readonly byte[] TwoSheets = Make.Excel(
        ("Deckblatt", false, []),
        ("Versteckt", true, [["x"], ["1"]]),
        ("Preise", false,
        [
            ["Preisliste Januar"],
            [],
            ["Nr", "Text", "Preis", "Stand", "Aktiv", "Code"],
            ["A1", "Ordner", 12.3, new DateTime(2027, 1, 2), true, new Make.Coded(42)],
            ["A2", null, 1249, new DateTime(2027, 1, 3, 8, 30, 0), false, null],
        ]),
        ("Alt", false, [["Nr", "Text"], ["B1", "Locher"]]));

    [Fact]
    public void Reads_the_first_sheet_that_people_see()
    {
        var table = Make.File(TwoSheets, "list.xlsx");
        Assert.Equal(FileKind.Excel, table.Kind);
        Assert.Equal("Preise", table.List);
        Assert.Equal(["Versteckt", "Preise", "Alt"], table.Lists.Select(list => list.Name));
        Assert.Equal(3, table.HeaderRow);
        Assert.Equal(["Nr", "Text", "Preis", "Stand", "Aktiv", "Code"], table.Names());
        Assert.Equal([4, 5], table.Rows().Select(row => row.Number));
    }

    [Fact]
    public void Numbers_dates_and_yes_or_no_keep_their_kind()
    {
        var row = Make.File(TwoSheets, "list.xlsx").Rows().First();
        Assert.Equal(Value.Of(12.3m), row.Cells[2]);
        Assert.Equal(Value.Of(new DateTime(2027, 1, 2)), row.Cells[3]);
        Assert.Equal(Value.Of(true), row.Cells[4]);
    }

    [Fact]
    public void A_code_keeps_the_zeros_that_Excel_shows() => Assert.Equal(Value.Of("00042"), Make.File(TwoSheets, "list.xlsx").Rows().First().Cells[5]);

    [Theory]
    [InlineData(12345, "000\\ 000", "012 345")]
    [InlineData(12345, "000 000", "012 345")]
    [InlineData(1234, "\"F-\"0000", "F-1234")]
    [InlineData(1234567, "00000", "1234567")]
    [InlineData(42, "00000;-00000", "00042")]
    [InlineData(1249, "0", "1249")]
    [InlineData(1249.5, "#,##0.00", "1249.5")]
    [InlineData(12.5, "0.00\\ \"€\"", "12.5")]
    [InlineData(0.19, "0%", "19%")]
    [InlineData(0.155, "0.0%", "15,5%")]
    [InlineData(0.07125, "0.000%", "7,1250%")]
    public void A_format_that_makes_another_value_counts(double number, string format, string expected) =>
        Assert.Equal(expected, Make.Sheet([["Nr", "x"], [new Make.Coded(number, format), "a"]]).Rows().Single().Cells[0].AsText());

    [Fact]
    public void Percent_is_the_same_in_every_cell()
    {
        using var table = Make.Sheet([["Nr", "Rabatt"], ["A1", new Make.Coded(0.15, "0%")], ["A2", "15 %"], ["A3", 15]]);
        var run = Make.Run(table, new Profile { Fields = [new("Rabatt", "Rabatt") { Steps = [new RemoveText("%")] }] }, null, Make.Field("Rabatt", FieldType.Number));
        Assert.Equal(["15", "15", "15"], run.Lines());
    }

    [Theory]
    [InlineData(42, "[$-407]00000", "00042")]
    [InlineData(42, "[Red]00000", "00042")]
    [InlineData(42, "00000_-", "00042")]
    [InlineData(42, "00000_ ;[Red]\\-00000\\ ", "00042")]
    [InlineData(42, "[$-407]\\D\\-00000", "D-00042")]
    [InlineData(42, "[>=1000]0000;000", "042")]
    [InlineData(1042, "[>=1000]0000;000", "1042")]
    [InlineData(42, "[>=1000]0000", "42")]
    [InlineData(0.19, "[=0]\"-\";0%", "19%")]
    [InlineData(15.5, "0.00[$%]", "15.5")]
    [InlineData(-0.19, "0%;[Red]-0%", "-19%")]
    public void Colours_languages_and_conditions_do_not_change_what_a_format_says(double number, string format, string expected) =>
        Assert.Equal(expected, Make.Sheet([["Nr", "x"], [new Make.Coded(number, format), "a"]]).Rows().Single().Cells[0].AsText());

    /// <summary>The comma in 15,5% comes from the engine. It says nothing about the prices beside it, and it is no mistake in a column with English numbers.</summary>
    [Fact]
    public void Percent_is_a_number_whatever_way_the_file_writes_them()
    {
        var fields = new[] { Make.Field("Rabatt", FieldType.Number), Make.Field("Preis", FieldType.Money), Make.Field("UVP", FieldType.Money) };
        using var table = Make.Sheet([["Nr", "Rabatt", "Preis", "UVP"], ["A1", new Make.Coded(0.155, "0.0%"), "1,250", "1,499.50"], ["A2", "7.5%", "2,300", "2,499.50"]]);
        foreach (var numbers in new NumberStyle?[] { null, NumberStyle.English })
        {
            var profile = new Profile { Numbers = numbers, Fields = [new("Rabatt", "Rabatt") { Steps = [new RemoveText("%")] }, new("Preis", "Preis"), new("UVP", "UVP")] };
            var run = Make.Run(table, profile, null, fields);
            Assert.Equal(["15.5|1250|1499.5", "7.5|2300|2499.5"], run.Lines());
            Assert.Empty(run.Codes());
        }

        // also without a step, with others, and in a condition; a text field shows what the sheet shows
        Assert.Equal("15.5", Percent(FieldType.Number));
        Assert.Equal("15.5", Percent(FieldType.Number, new FirstNumber()));
        Assert.Equal("15.5", Percent(FieldType.Number, new ReadNumber(NumberStyle.English)));
        Assert.Equal("31", Percent(FieldType.Number, new Calculate(Calculation.Times, 2)));
        Assert.Equal("15,5%", Percent(FieldType.Text));
        Assert.Equal("ab 15,5%", Percent(FieldType.Text, new PutInFront("ab ")));

        static string Percent(FieldType type, params Step[] steps) => Make.One(Make.Field("f", type), Make.Sheet([["v", "w"], [new Make.Coded(0.155, "0.0%"), "1,499.50 €"]]), steps).Value.AsText();
    }

    [Theory]
    [InlineData("t=\"e\"", "<f>X()</f><v>Err:502</v>", "Err:502")]
    [InlineData("t=\"e\"", "<v>#ERROR!</v>", "#ERROR!")]
    [InlineData("t=\"e\"", "<v></v>", "#ERROR")]
    [InlineData("", "<v>12,50</v>", "12,50")]
    [InlineData("t=\"n\"", "<v>1,250</v>", "1,250")]
    public void No_error_becomes_an_empty_price_or_another_one(string attributes, string inside, string found)
    {
        using var table = Make.Sheet([["Nr", "Preis"], ["A1", 5], ["A2", new Make.Raw(attributes, inside)]]);
        var run = Make.Run(table, new Profile { RowRules = [new FillFromAbove("Preis")], Fields = [new("Preis", "Preis")] }, null, Make.Field("Preis", FieldType.Money));
        var finding = Assert.Single(run.Check().Findings);
        Assert.Equal((ProblemCode.CellError, found, 1), (finding.Code, finding.Example, finding.Rows));
    }

    [Fact]
    public void An_error_in_a_cell_is_no_empty_price()
    {
        using var table = Make.Sheet([["Nr", "Preis"], ["A1", 12.5], ["A2", new Make.Raw("t=\"e\"", "<v>#N/A</v>")], ["A3", new Make.Raw("t=\"e\"", "<v>#DIV/0!</v>")]]);
        var fields = new[] { Make.Field("Nr"), Make.Field("Preis", FieldType.Money) };
        var finding = Assert.Single(Make.Run(table, null, null, fields).Check().Findings);
        Assert.Equal((ProblemCode.CellError, 2, "#N/A", true), (finding.Code, finding.Rows, finding.Example, finding.Blocks));

        // neither the price above nor a text field hides it
        Assert.Equal([ProblemCode.CellError], Make.Run(table, new Profile { RowRules = [new FillFromAbove("Preis")] }).Codes());
    }

    [Fact]
    public void A_formula_that_was_never_calculated_is_no_empty_price()
    {
        using var table = Make.Sheet([["Nr", "Preis"], ["A1", new Make.Raw("", "<f>B9*2</f><v>25</v>")], ["A2", new Make.Raw("", "<f>B2*1.1</f>")], ["A3", new Make.Raw("", "<f>B2*1.2</f><v></v>")], ["A4", 7]]);
        var run = Make.Run(table, null, null, Make.Field("Nr"), Make.Field("Preis", FieldType.Money));
        var finding = Assert.Single(run.Check().Findings);
        Assert.Equal((ProblemCode.NotCalculated, 2, "=B2*1.1"), (finding.Code, finding.Rows, finding.Example));
        Assert.Equal("A1|25", run.Lines()[0]);
    }

    [Fact]
    public void A_formula_with_nothing_as_its_result_is_an_empty_cell()
    {
        const string formula = "<f>IF(D2=\"\",\"\",D2)</f>";
        using var table = Make.Sheet(
        [
            ["Nr", "Preis", "Text"],
            ["A1", 5, new Make.Raw("t=\"str\"", formula + "<v></v>")],
            ["A2", 6, new Make.Raw("t=\"str\"", formula + "<v/>")],
            ["A3", 7, new Make.Raw("t=\"str\"", formula)],
            [new Make.Raw("t=\"str\"", formula + "<v></v>"), new Make.Raw("t=\"str\"", formula + "<v></v>")],
        ]);
        Assert.Equal(["A1|5|", "A2|6|", "A3|7|=IF(D2=\"\",\"\",D2)"], table.Lines());
        Assert.Equal([ProblemCode.NotCalculated], Make.Run(table).Codes());
    }

    [Fact]
    public void Dates_of_the_strict_format_keep_day_and_month()
    {
        using var table = Make.Sheet([["Nr", "ab"], ["A1", new Make.Raw("t=\"d\" s=\"1\"", "<v>2027-01-02T00:00:00</v>")], ["A2", new Make.Raw("t=\"d\" s=\"1\"", "<v>2027-04-05T08:30:00</v>")]]);
        Assert.Equal(["A1|2027-01-02", "A2|2027-04-05 08:30:00"], table.Lines());
    }

    [Fact]
    public void A_time_is_no_day_and_a_nothing_is_no_date()
    {
        using var table = Make.Sheet([["Nr", "ab"], ["A1", new Make.Coded(0, "dd\\.mm\\.yyyy")], ["A2", new Make.Coded(0.354166666666667, "h:mm")]]);
        Assert.Equal(["A1|00.01.1900", "A2|08:30:00"], table.Lines());
        Assert.Equal([ProblemCode.NotADate], Make.Run(table, null, null, Make.Field("Nr"), Make.Field("ab", FieldType.Date)).Codes());
    }

    [Fact]
    public void A_merged_price_counts_for_all_its_rows()
    {
        const string merged = "<mergeCells count=\"2\"><mergeCell ref=\"C2:C4\"/><mergeCell ref=\"A5:B5\"/></mergeCells>";
        using var table = Make.Sheet([["Nr", "Farbe", "Preis"], ["A1", "rot", 12.5], ["A2", "blau"], ["A3", "grün"], ["Zubehör"], ["A4", "rot", 7]], merged);
        Assert.Equal(["A1|rot|12.5", "A2|blau|12.5", "A3|grün|12.5", "Zubehör||", "A4|rot|7"], table.Lines());
    }

    [Fact]
    public void An_article_in_two_merged_lines_is_no_second_one_without_a_word()
    {
        using var table = Make.Sheet([["Nr", "Preis", "Text"], ["A1", 12.5, "Pumpe"], [null, null, "aus Messing"], ["A2", 7, "Rohr"], [], ["Alle Preise netto"], []], Merged("A2:A3", "B2:B3", "A4:A5", "B4:B5", "C4:C5", "A6:C7"));
        var run = Make.Run(table);
        Assert.Equal(["A1|12.5|Pumpe", "A1|12.5|aus Messing", "A2|7|Rohr", "Alle Preise netto||"], run.Lines());
        var finding = Assert.Single(run.Check().Findings);
        Assert.Equal((ProblemCode.RepeatedNumber, false, 3), (finding.Code, finding.Blocks, finding.FirstRows.Single()));

        // a merged group says nothing about the article
        using var groups = Make.Sheet([["Gruppe", "Nr", "Preis"], ["Pumpen", "A1", 5], [null, "A2", 6]], Merged("A2:A3"));
        Assert.Empty(Make.Run(groups).Codes());
    }

    /// <summary>The number of an article may stand below "Artikel", and not every number is the one of an article.</summary>
    [Theory]
    [InlineData("Artikel", "Text", "A1", "aus Messing", true)]
    [InlineData("Kürzel", "Text", "A1", "aus Messing", true)]
    [InlineData("WG-Nr.", "Artikel", "10", "S2", false)]
    [InlineData("Lieferanten-Nr.", "Modell", "70001", "X2", false)]
    [InlineData("Zolltarifnummer", "Produkt", "84818081", "Hahn DN20", false)]
    [InlineData("Artikel", "Farbe", "Shirt", "blau", false)]
    public void Only_the_number_of_the_article_is_a_repeated_one(string merged, string beside, string above, string text, bool isRepeated)
    {
        using var table = Make.Sheet([[merged, beside, "Preis"], [above, "S1", 12.5], [null, text, 13.5]], Merged("A2:A3"));
        Assert.Equal(isRepeated ? [ProblemCode.RepeatedNumber] : [], Make.Run(table).Codes());
    }

    [Fact]
    public void A_price_merged_across_columns_is_named()
    {
        using var table = Make.Sheet([["Nr", "Preis S", "Preis M", "Preis L"], ["A1", 12.5], ["A2"], ["A3", 7, 8, 9], ["Zubehör"], [2027]], Merged("B2:D3", "A5:D5", "A6:D6"));
        var run = Make.Run(table);
        Assert.Equal(["A1|12.5||", "A2|12.5||", "A3|7|8|9", "Zubehör|||", "2027|||"], run.Lines());
        var finding = Assert.Single(run.Check().Findings);
        Assert.Equal((ProblemCode.MergedAcross, false, 2), (finding.Code, finding.Blocks, finding.Rows));

        // when the name covers the same columns nothing is missing
        using var wide = Make.Sheet([["Nr", "Preis", null, "Text"], ["A1", 12.5, null, "Pumpe"], ["A2", 7, null, "Rohr"]], Merged("B1:C1", "B2:C2", "B3:C3"));
        Assert.Empty(Make.Run(wide).Codes());
    }

    [Theory]
    [InlineData("€", "kg", new[] { "A1|Pumpe|10|1.5" })]
    [InlineData("5", "kg", new[] { "||5|kg", "A1|Pumpe|10|1.5" })]
    public void A_row_with_units_below_merged_names_is_no_article(string price, string weight, string[] lines)
    {
        using var table = Make.Sheet([["Nr", "Text", "Preis", "Gewicht"], [null, null, price, weight], ["A1", "Pumpe", 10, 1.5]], Merged("A1:A2", "B1:B2"));
        Assert.Equal(1, table.HeaderRow);
        Assert.Equal(lines, table.Lines());
        Assert.Equal(lines.Length, table.RowCount);
    }

    [Theory]
    [InlineData("S", "M", "L")]
    [InlineData("ab 1", "ab 10", "ab 100")]
    [InlineData("36", "38", "40")]
    [InlineData("EK", "VK", "UVP")]
    public void Names_below_a_merged_heading_are_the_names(string first, string second, string third)
    {
        object?[][] rows = [["Artikelnummer", "Modell", "Preis"], [null, null, first, second, third], ["A1", "Shirt", 19.9, 19.9, 21.9], ["A2", "Hose", 49.9, 49.9, 54.9]];
        using var table = Make.Sheet(rows, Merged("A1:A2", "B1:B2", "C1:E1"));
        Assert.Equal(["Artikelnummer", "Modell", first, second, third], table.Names());
        Assert.Equal(["A1|Shirt|19.9|19.9|21.9", "A2|Hose|49.9|49.9|54.9"], table.Lines());

        // with the units in a third row
        using var units = Make.Sheet([rows[0], rows[1], [null, null, "€", "€", "€"], .. rows[2..]], Merged("A1:A3", "B1:B3", "C1:E1"));
        Assert.Equal(table.Names(), units.Names());
        Assert.Equal(table.Lines(), units.Lines());
    }

    [Fact]
    public void A_word_below_a_name_belongs_to_it()
    {
        using var table = Make.Sheet([["Nr", "Preis", "Preis", "Gewicht"], [null, "netto", "brutto", "kg"], ["A1", 10, 11.9, 1.5]], Merged("A1:A2"));
        Assert.Equal(["Nr", "Preis netto", "Preis brutto", "Gewicht"], table.Names());
        Assert.Equal(["A1|10|11.9|1.5"], table.Lines());

        // also when the first row is chosen by hand and shorter than the second one
        var file = Make.Excel(Merged("A1:A2"), ("a", false, [["Nr", "Preis"], [null, "EK", "VK"], ["A1", 10, 11.9]]));
        Assert.Equal(["Nr", "Preis EK", "VK"], Make.File(file, "list.xlsx", new ReadOptions { HeaderRow = 1 }).Names());
    }

    [Fact]
    public void Another_sheet_can_be_chosen()
    {
        Assert.Equal(["B1|Locher"], Make.File(TwoSheets, "list.xlsx", new ReadOptions { List = "alt" }).Lines());
        var error = Assert.Throws<ReadException>(() => Make.File(TwoSheets, "list.xlsx", new ReadOptions { List = "Januar" }));
        Assert.Equal(ReadProblem.ListMissing, error.Problem);
        Assert.Equal(Make.File(TwoSheets, "list.xlsx").Lists, error.Lists);
    }

    [Fact]
    public void The_content_counts_and_not_the_ending()
    {
        Assert.Equal(FileKind.Excel, Make.File(TwoSheets, "list.csv").Kind);
        Assert.Equal(["1|a"], Make.File("Nr;Text\n1;a"u8.ToArray(), "list.xls").Lines());
    }

    [Fact]
    public void Reads_the_oldest_xls()
    {
        // two rows in the format of Excel 2: begin, texts, a number, end
        var file = new MemoryStream();
        Record(0x0009, [2, 0, 0x10, 0]);
        Text(0, 0, "Nr");
        Text(0, 1, "Preis");
        Text(1, 0, "A1");
        Record(0x0003, [1, 0, 1, 0, 0, 0, 0, .. BitConverter.GetBytes(12.5)]);
        Record(0x000A, []);
        Assert.Equal(["A1|12.5"], Make.File(file.ToArray(), "list.xls").Lines());

        void Text(byte row, byte column, string text) => Record(0x0004, [row, 0, column, 0, 0, 0, 0, (byte)text.Length, .. Encoding.ASCII.GetBytes(text)]);

        void Record(short id, byte[] data)
        {
            file.Write(BitConverter.GetBytes(id));
            file.Write(BitConverter.GetBytes((short)data.Length));
            file.Write(data);
        }
    }

    [Fact]
    public void A_broken_file_says_so()
    {
        Assert.Equal(ReadProblem.Damaged, Make.Fails(TwoSheets[..200], "list.xlsx"));
        Assert.Equal(ReadProblem.Damaged, Make.Fails([0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, .. new byte[600]], "list.xls"));
        Assert.Equal(ReadProblem.Empty, Make.Fails(Make.Excel(("Leer", false, [])), "list.xlsx"));
    }

    private static string Merged(params string[] ranges) => $"<mergeCells>{string.Concat(ranges.Select(range => $"<mergeCell ref=\"{range}\"/>"))}</mergeCells>";

    [Fact]
    public void Other_kinds_are_refused()
    {
        Assert.Equal("PDF", Assert.Throws<ReadException>(() => Make.File("%PDF-1.7 ..."u8.ToArray(), "list.pdf")).Detail);
        Assert.Equal(ReadProblem.UnknownKind, Make.Fails([0x89, 0x50, 0x4E, 0x47, 0, 0, 0, 1, 2, 3], "list.png"));
        Assert.Equal(ReadProblem.UnknownKind, Make.Fails("<html><table><tr><td>1</td></tr></table></html>"u8.ToArray(), "list.xls"));

        var old = """<?xml version="1.0"?><?mso-application progid="Excel.Sheet"?><Workbook xmlns="urn:schemas-microsoft-com:office:spreadsheet"><Worksheet/></Workbook>"""u8.ToArray();
        Assert.Equal("Excel 2003 XML", Assert.Throws<ReadException>(() => Make.File(old, "list.xls")).Detail);
    }
}
