using System.Text;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Tests;

public sealed class DelimitedTests
{
    [Theory]
    [InlineData("a;b\n1;2", ';')]
    [InlineData("a,b\n1,2", ',')]
    [InlineData("a\tb\n1\t2", '\t')]
    [InlineData("a|b\n1|2", '|')]
    [InlineData("Nr;Preis\nA1;2,49\nA2;3,99", ';')]
    [InlineData("A1;2,49;3,99\nA2;3,99;4,49", ';')]
    [InlineData("Nr,Text\n1,\"a;b\"\n2,\"c;d\"", ',')]
    [InlineData("Preisliste Januar\n\nNr;Text;Preis\n1;a, b, c;2\n2;d;3\n3;e, f;4", ';')]
    [InlineData("Nr|Staffel\nA|10:11,90;50:10,90\nB|10:11,90;50:10,90", '|')]
    public void Finds_the_delimiter(string text, char expected) => Assert.Equal(expected, Make.Csv(text).Delimiter);

    [Fact]
    public void Quotes_and_line_breaks_inside_a_cell()
    {
        var table = Make.Csv("Nr;Text;Preis\n1;\"Rohr; \"\"dick\"\"\nverzinkt\";5\n2;kurz;6");
        Assert.Equal(["1|Rohr; \"dick\"\nverzinkt|5", "2|kurz|6"], table.Lines());
    }

    [Theory]
    [InlineData("Rohr 1/2\" lang", "Rohr 1/2\" lang")] // no quotes around it
    [InlineData("\"Rohr 1/2\" lang\"", "Rohr 1/2\" lang")] // quotes around it, the one inside not doubled
    [InlineData("\"Extra\" stark", "\"Extra\" stark")] // only the first word in quotes
    [InlineData("\"offen", "\"offen")]
    [InlineData("  \"mit Rand\"  ", "mit Rand")]
    [InlineData("\"\"", "")]
    public void A_stray_quote_is_just_a_character(string cell, string expected)
    {
        var table = Make.Csv($"Nr;Text;Preis\n1;{cell};5\n2;\"zwei\";6\n3;drei;7");
        Assert.Equal([$"1|{expected}|5", "2|zwei|6", "3|drei|7"], table.Lines());
    }

    [Fact]
    public void Short_rows_are_filled_and_surplus_cells_get_a_column()
    {
        var table = Make.Csv("Nr;Text\n1\n2;b;zu viel\n3;c");
        Assert.Equal(["Nr", "Text", "Empty1"], table.Names());
        Assert.Equal(["1||", "2|b|zu viel", "3|c|"], table.Lines());
    }

    [Fact]
    public void Windows_1252_keeps_euro_and_umlauts()
    {
        var table = Make.Csv("Größe;Preis\nXL;5 €", encoding: Make.Windows1252);
        Assert.Equal(TextEncoding.Windows1252, table.Encoding);
        Assert.Equal(["Größe", "Preis"], table.Names());
        Assert.Equal(["XL|5 €"], table.Lines());
    }

    [Fact]
    public void The_only_umlaut_may_stand_in_the_last_row()
    {
        var rows = string.Concat(Enumerable.Range(1, 20_000).Select(i => $"{i};Artikel\n"));
        Assert.Equal("Tür", Make.Csv($"Nr;Text\n{rows}x;Tür", encoding: Make.Windows1252).Rows().Last().Cells[1].AsText());
        Assert.Equal("Tür", Make.Csv($"Nr;Text\n{rows}x;Tür").Rows().Last().Cells[1].AsText());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Utf16_with_and_without_a_mark(bool mark)
    {
        var bytes = Encoding.Unicode.GetBytes("Nr;Text\n1;Tür\n2;Tor");
        var table = Make.File(mark ? [.. Encoding.Unicode.GetPreamble(), .. bytes] : bytes, "list.txt");
        Assert.Equal(["Nr", "Text"], table.Names());
        Assert.Equal(["1|Tür", "2|Tor"], table.Lines());
    }

    [Fact]
    public void A_byte_order_mark_is_not_part_of_the_first_name() => Assert.Equal("Nr", Make.File([0xEF, 0xBB, 0xBF, .. "Nr;Text\n1;a"u8], "list.csv").Columns[0].Name);

    [Fact]
    public void The_line_that_tells_Excel_the_delimiter_is_no_data()
    {
        var table = Make.Csv("sep=~\nNr~Text\n1~a;b");
        Assert.Equal('~', table.Delimiter);
        Assert.Equal(["1|a;b"], table.Lines());
    }

    [Fact]
    public void Titles_above_the_header_are_skipped()
    {
        var table = Make.Csv("Preisliste Januar 2027;;;\nAlle Preise netto;;;\nNr;Text;Preis;Bestand\nOrdner;;;\n1;a;2,49;10\n2;b;3,49;11");
        Assert.Equal(3, table.HeaderRow);
        Assert.Equal(["Nr", "Text", "Preis", "Bestand"], table.Names());
        Assert.Equal(["Ordner|||", "1|a|2,49|10", "2|b|3,49|11"], table.Lines());
        Assert.Equal([4, 5, 6], table.Rows().Select(row => row.Number));
        Assert.Equal("Preisliste Januar 2027", table.Start[0].Cells[0].AsText());
    }

    /// <summary>Empty columns are left out of the table, but the raw rows still have them. So a page can say above which cells a column stands.</summary>
    [Fact]
    public void A_column_knows_its_place_in_the_raw_rows()
    {
        var table = Make.Csv("Nr;;Text;;Preis\n1;;a;;2,49\n2;;b;;3,49");
        Assert.Equal([("Nr", 0), ("Text", 2), ("Preis", 4)], table.Columns.Select(column => (column.Name, column.Place)));
        Assert.All(table.Columns, column => Assert.Equal(column.Name, table.Start[0].Cells[column.Place].AsText()));
        Assert.Equal(["1|a|2,49", "2|b|3,49"], table.Lines());
    }

    [Fact]
    public void A_file_that_starts_with_data_has_no_header()
    {
        var table = Make.Csv("4711;Ordner;2,49\n4712;Locher;3,49");
        Assert.Equal(0, table.HeaderRow);
        Assert.Equal(["Column 1", "Column 2", "Column 3"], table.Names());
        Assert.Equal(2, table.RowCount);
    }

    [Theory]
    [InlineData("Nr;Text;VK 1;VK 2;VK 3;VK 4\n1;a;2;3;4;5")]
    [InlineData("Nr;ab 10;ab 50\n1;2;3")]
    public void Names_with_numbers_are_names(string text) => Assert.Equal(1, Make.Csv(text).HeaderRow);

    [Fact]
    public void The_user_decides_about_the_header()
    {
        const string text = "x;y\nNr;Text\n1;a";
        Assert.Equal(["Nr", "Text"], Make.Csv(text, new ReadOptions { HeaderRow = 2 }).Names());
        Assert.Equal(["x|y", "Nr|Text", "1|a"], Make.Csv(text, new ReadOptions { HeaderRow = 0 }).Lines());
        Assert.Equal(ReadProblem.HeaderRowMissing, Assert.Throws<ReadException>(() => Make.Csv(text, new ReadOptions { HeaderRow = 9 })).Problem);
    }

    [Fact]
    public void Names_are_always_there_and_never_twice()
    {
        var table = Make.Csv("Nr;Preis;;preis;;Preis_2; Art \n1;2;3;4;;6;7\n1;2;3;4;;6;7");
        Assert.Equal(["Nr", "Preis", "Empty1", "preis_2", "Preis_2_2", "Art"], table.Names());
        Assert.Equal(1, table.IndexOf("PREIS"));
        Assert.Equal("1|2|3|4|6|7", table.Lines()[0]);
    }

    [Fact]
    public void Empty_rows_and_empty_columns_without_a_name_fall_away()
    {
        var table = Make.Csv("Nr;;Text;\n;;;\n1;;a;\n\n   ; ;;\n2;;b;");
        Assert.Equal(["Nr", "Text"], table.Names());
        Assert.Equal(["1|a", "2|b"], table.Lines());
        Assert.Equal([3, 6], table.Rows().Select(row => row.Number));
    }

    [Fact]
    public void A_column_with_a_name_stays_even_when_it_is_empty() => Assert.Equal(["Nr", "Text"], Make.Csv("Nr;Text\n1;\n2;").Names());

    [Fact]
    public void Rows_can_be_read_again_and_again()
    {
        var table = Make.Csv("Nr;Text\n1;a\n2;b");
        Assert.Equal(table.Lines(), table.Lines());
    }

    [Fact]
    public void Every_column_knows_how_it_writes_numbers()
    {
        var table = Make.Csv("Nr;EK;VK;Menge\n1;12,50 €;12.50;1.200\n2;1.249,00 €;1,249.00;900");
        Assert.Equal(NumberStyle.German, table.Columns[1].Style.Numbers);
        Assert.Equal(NumberStyle.English, table.Columns[2].Style.Numbers);
        Assert.True(table.Columns[3].Style.NumbersUnsure);
        Assert.Equal(["12,50 €", "1.249,00 €"], table.Columns[1].Samples);
        Assert.Equal(2, table.Columns[1].Filled);
    }

    [Fact]
    public void Dates_with_slashes_are_decided_by_the_column()
    {
        var table = Make.Csv("Nr;ab;bis;am\n1;05/04/2026;04/25/2026;05/04/2026\n2;25/04/2026;05/04/2026;06/04/2026");
        Assert.Equal(DateStyle.DayFirst, table.Columns[1].Style.Dates);
        Assert.Equal(DateStyle.MonthFirst, table.Columns[2].Style.Dates);
        Assert.False(table.Columns[1].Style.DatesUnsure);
        Assert.True(table.Columns[3].Style.DatesUnsure);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\n\n  \n")]
    [InlineData(";;;\n;;")]
    public void Nothing_in_the_file(string text) => Assert.Equal(ReadProblem.Empty, Make.Fails(Encoding.UTF8.GetBytes(text), "list.csv"));

    [Fact]
    public void Only_a_header_is_a_list_without_rows()
    {
        var table = Make.Csv("Nr;Text");
        Assert.Equal(0, table.RowCount);
        Assert.Empty(table.Rows());
    }
}
