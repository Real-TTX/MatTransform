using System.Text;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Writing;

namespace MatTransform.Engine.Tests;

/// <summary>A quote that does not belong to a pair must not swallow the articles below it, and a long text in quotes must not fall apart into articles.</summary>
public sealed class QuoteTests
{
    [Fact]
    public void A_text_in_quotes_that_ends_with_inches_keeps_its_row()
    {
        Assert.Equal(["A1|12,50|Rohr 1/2\"", "A2|13,50|Bogen"], Make.Csv("\"Nr\";\"Preis\";\"Text\"\n\"A1\";\"12,50\";\"Rohr 1/2\"\"\n\"A2\";\"13,50\";\"Bogen\"").Lines());
        Assert.Equal(["A1|Rohr 1/2\"|12,50", "A2|Bogen|13,50", "A3|Muffe 1\"|14,50"], Make.Csv("Nr;Text;Preis\n\"A1\";\"Rohr 1/2\"\";12,50\n\"A2\";\"Bogen\";13,50\n\"A3\";\"Muffe 1\"\";14,50").Lines());
        Assert.Equal(["A1|Monitor 24\"|129.00", "A2|Kabel|9.50", "A3|Monitor 27\"|199.00"], Make.Csv("sku,name,price\n\"A1\",\"Monitor 24\"\",129.00\n\"A2\",\"Kabel\",9.50\n\"A3\",\"Monitor 27\"\",199.00").Lines());
    }

    [Fact]
    public void A_quote_without_a_partner_does_not_run_on_to_another_row()
    {
        Assert.Equal(["A1|\"Profi Rohr|12,50", "A2|Bogen|13,50", "A3|Rohr 1/2\"|14,50"], Make.Csv("Nr;Text;Preis\nA1;\"Profi Rohr;12,50\nA2;Bogen;13,50\nA3;Rohr 1/2\";14,50").Lines());
        Assert.Equal(["A1|Bogen|12,50", "A2|\"|13,50", "A3|\"|14,50"], Make.Csv("Nr;Text;Preis\nA1;Bogen;12,50\nA2;\";13,50\nA3;\";14,50").Lines());
    }

    [Fact]
    public void Many_rows_below_an_open_quote_stay_rows()
    {
        var rows = string.Concat(Enumerable.Range(2, 300).Select(i => $"A{i};Bogen {i};{i},50\n"));
        Assert.Equal(302, Make.Csv($"Nr;Text;Preis\nA1;\"offen;12,50\n{rows}A999;Rohr 1/2\";14,50").RowCount);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(205)]
    [InlineData(5000)]
    public void A_long_text_in_quotes_is_one_cell(int lines)
    {
        var text = "<ul>\n" + string.Concat(Enumerable.Range(1, lines).Select(i => $"<li>Punkt {i}; rot, matt</li>\n")) + "</ul>";
        var table = Make.Csv($"Nr;Text;Preis\nA1;\"{text}\";12,50\nA2;Bogen;13,50");
        Assert.Equal([$"A1|{text}|12,50", "A2|Bogen|13,50"], table.Lines());
        Assert.Equal(table.Lines(), Make.File(Encoding.UTF8.GetBytes(Make.Write(new CsvFormat(), table)), "again.csv").Lines());
    }

    [Fact]
    public void A_table_inside_of_a_text_stays_in_the_text()
    {
        const string text = "Maße:\nL;B;H\n10;20;30\n11;21;31\nEnde";
        Assert.Equal([$"A1|{text}|rot|12,50", "A2|Bogen|blau|13,50"], Make.Csv($"Nr;Text;Farbe;Preis\nA1;\"{text}\";rot;12,50\nA2;Bogen;blau;13,50").Lines());
    }

    [Fact]
    public void A_line_with_a_delimiter_too_many_is_held_back()
    {
        using var table = Make.Csv("Nr;Text;Preis\nA1;Rohr;12,50\nA2;Bogen 1;2;13,50\nA3;Muffe;14,50");
        Assert.Equal(["Nr", "Text", "Preis", "Empty1"], table.Names());
        Assert.Equal([false, true, false], table.Rows().Select(row => row.TooManyCells));
        var report = Make.Run(table).Check();
        var finding = Assert.Single(report.Findings);
        Assert.Equal((1, Values.ProblemCode.TooManyCells, true), (report.HeldBack, finding.Code, finding.Blocks));
        Assert.Equal([3], finding.FirstRows);

        // when most lines are longer, it is the header that lacks a name
        Assert.DoesNotContain(true, Make.Csv("Nr;Text\nA1;Rohr;12,50\nA2;Bogen;13,50\nA3;Muffe").Rows().Select(row => row.TooManyCells));
        Assert.DoesNotContain(true, Make.Csv("Nr;Text\nA1;Rohr;\nA2;Bogen;\nA3;Muffe").Rows().Select(row => row.TooManyCells));
    }

    [Fact]
    public void Marks_in_the_middle_and_the_end_of_old_files_fall_away()
    {
        Assert.Equal(["A1|Rohr", "A2|Bogen"], Make.Csv("Nr;Text\r\nA1;Rohr\r\n\uFEFFA2;Bogen\r\n\u001A").Lines());
        Assert.Equal(["Nr", "Text"], Make.Csv("\uFEFF\uFEFFNr;Text\nA1;Rohr").Names());
    }

    [Fact]
    public void A_damaged_umlaut_does_not_turn_the_others_into_rubbish()
    {
        byte[] bytes = [.. "Nr;Größe;Text\nA1;5;Dübel für Beton\nA2;6;Türschl"u8, 0xC3, .. ";\nA3;7;Schlüssel"u8];
        using var table = Make.File(bytes, "list.csv");
        Assert.Equal((TextEncoding.Utf8, 1), (table.Encoding, table.DamagedCharacters));
        Assert.Equal(["Nr", "Größe", "Text"], table.Names());
        Assert.Equal("A3|7|Schlüssel", table.Lines()[2]);

        using var windows = Make.Csv("Nr;Größe\nA1;Dübel für Beton", encoding: Make.Windows1252);
        Assert.Equal((TextEncoding.Windows1252, 0), (windows.Encoding, windows.DamagedCharacters));
    }
}
