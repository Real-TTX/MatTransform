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
    public void Another_sheet_can_be_chosen()
    {
        Assert.Equal(["B1|Locher"], Make.File(TwoSheets, "list.xlsx", new ReadOptions { List = "alt" }).Lines());
        Assert.Equal(ReadProblem.ListMissing, Make.Fails(TwoSheets, "list.xlsx", new ReadOptions { List = "Januar" }));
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

    [Fact]
    public void Other_kinds_are_refused()
    {
        Assert.Equal(ReadProblem.UnknownKind, Make.Fails("%PDF-1.7 ..."u8.ToArray(), "list.pdf"));
        Assert.Equal(ReadProblem.UnknownKind, Make.Fails([0x89, 0x50, 0x4E, 0x47, 0, 0, 0, 1, 2, 3], "list.png"));
        Assert.Equal(ReadProblem.UnknownKind, Make.Fails("<html><table><tr><td>1</td></tr></table></html>"u8.ToArray(), "list.xls"));
    }
}
