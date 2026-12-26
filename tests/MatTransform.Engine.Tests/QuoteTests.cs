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

    [Theory]
    [InlineData("Nr;Text;Preis\nA1;\"Profi Rohr;auf Anfrage\nA2;Bogen;13,50\nA3;Rohr 1/2\";14,50\nA4;Muffe;15,50")]
    [InlineData("Nr;Text;Preis\nA1;\"Profi Rohr;12,50\nA2;Bogen;auf Anfrage\nA3;Rohr 1/2\";14,50\nA4;Muffe;15,50")]
    [InlineData("Nr;Text;Preis\nA1;\"Profi Rohr;\nA2;Bogen;13,50\nA3;Rohr 1/2\";14,50\nA4;Muffe;15,50")]
    [InlineData("Nr;Text;Farbe\nA1;\"Profi Rohr;rot\nA2;Bogen;blau\nA3;Muffe;rot\nA4;Rohr 1/2\";blau\nA5;Kappe;rot")]
    [InlineData("Nr;Text;Farbe\n4711;\"Profi Rohr;rot\nKH-12;Bogen;blau\nBX9;Rohr 1/2\";blau\n4712;Kappe;rot\n4713;Kappe;rot\nKH-13;Hahn;blau\nBX7;Hahn;blau")]
    [InlineData("Marke;Text;Preis\nFalkner;\"Profi Rohr;auf Anfrage\nPellin;Bogen;13,50\nTannhof;Rohr 1/2\";14,50\nFalkner;Kappe;15,50")]
    [InlineData("Marke;Text;Farbe\nFalkner;\"Profi Rohr;rot\nPellin;Bogen;blau\nTannhof;Rohr 1/2\";rot\nFalkner;Kappe;rot")]
    [InlineData("Preis;Text;Farbe\n12,50;\"Profi Rohr;rot\n13,50;Bogen 1/2\";blau\n14,50;Kappe;rot\n15,50;Kappe;rot")]
    public void Rows_below_an_open_quote_stay_rows_without_prices_too(string text) => Assert.Equal(text.Replace(';', '|').Split('\n')[1..], Make.Csv(text).Lines());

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

    [Theory]
    [InlineData("Nr;Preis;Text\nA1;12,50;{0}\nA2;13,50;Bogen\nA3;14,50;Muffe", "Staffel:\nab 10;11,50;je Stück\nab 50;10,50;je Stück\nab 100;9,50;je Stück\nzzgl. MwSt.")]
    [InlineData("Nr;Preis;Text\nA1;12,50;{0}\nA2;13,50;Bogen", "Rohr\nBreite;20;cm")]
    [InlineData("Nr;Text\n4711;{0}\n4712;Bogen\n4713;Muffe", "Schraubenset\n10 Stück; verzinkt")]
    [InlineData("Nr;Text;Preis\n4711;{0};12,50\n4712;Bogen;13,50", "passt zu\n4712; 4713")]
    [InlineData("Nr;Marke;Preis\n4711;Falkner;12,50\n4712;{0};13,50\n4713;Pellin;14,50", ";")]
    public void A_text_whose_lines_look_like_rows_is_one_cell(string file, string text)
    {
        using var table = Make.Csv(string.Format(null, file, $"\"{text}\""));
        Assert.Contains(text, table.Rows().SelectMany(row => row.Cells).Select(cell => cell.AsText()));
        Assert.Equal(file.Split('\n').Length - 1, table.RowCount);
        Assert.Equal(table.Lines(), Make.Csv(Make.Write(new CsvFormat(), table)).Lines());
    }

    [Fact]
    public void A_cell_may_begin_with_a_quoted_word()
    {
        Assert.Equal("A1|\"Profi\" Rohr|3/4\"|12,50", Make.Csv("Nr;Text;Zusatz;Preis\nA1;\"Profi\" Rohr;3/4\";12,50\nA2;Bogen;1/2\";13,50\nA3;Muffe;rot;14,50").Lines()[0]);
        Assert.Equal("A2|\"|\"|13,50", Make.Csv("Nr;Marke;Farbe;Preis\nA1;Falkner;rot;12,50\nA2;\";\";13,50\nA3;\";blau;14,50").Lines()[1]);
    }

    [Fact]
    public void Quotes_inside_of_html_may_be_single_ones()
    {
        const string rest = "A2;Bogen;13,50\nA3;Muffe;14,50";
        Assert.Equal(["A1|<p class=\"x\">Rohr\nverzinkt</p>|12,50", "A2|Bogen|13,50", "A3|Muffe|14,50"], Make.Csv("Nr;Text;Preis\nA1;\"<p class=\"x\">Rohr\nverzinkt</p>\";12,50\n" + rest).Lines());
        Assert.Equal("A1|<p style=\"color:red; margin:0\">Rohr</p>|12,50", Make.Csv("Nr;Text;Preis\nA1;\"<p style=\"color:red; margin:0\">Rohr</p>\";12,50\n" + rest).Lines()[0]);

        // here the quotes belong to the names, and the first line only lacks its last cell
        Assert.Equal(["A1|\"Profi\" Rohr|12,50|", "A2|Bogen 1/2\"|13,50|neu", "A3|Muffe|14,50|neu"], Make.Csv("Nr;Text;Preis;Hinweis\nA1;\"Profi\" Rohr;12,50\nA2;Bogen 1/2\";13,50;neu\nA3;Muffe;14,50;neu").Lines());
    }

    [Fact]
    public void A_code_that_Excel_shall_not_touch_is_the_code() =>
        Assert.Equal(["00042|Rohr|12,50", "00043|Bogen;lang|13,50", "00044|Muffe|14,50"], Make.Csv("Nr;Text;Preis\n=\"00042\";Rohr;12,50\n\"=\"\"00043\"\"\";=\"Bogen;lang\";13,50\n=\"00044\";Muffe;=\"14,50\"").Lines());

    [Fact]
    public void A_line_that_Excel_has_put_into_quotes_is_a_row()
    {
        Assert.Equal(["A1|Rohr, lang|12.50", "A2|Bogen|13.50"], Make.Csv("sku,name,price\n\"A1,\"\"Rohr, lang\"\",12.50\"\nA2,Bogen,13.50").Lines());
        Assert.Equal(["A1|Rohr|12,50", "A2|Bogen|13", "A3|Muffe|14,50"], Make.Csv("Nr;Text;Preis\n\"A1;Rohr;12,50\"\nA2;Bogen;13\n\"A3;Muffe;14,50\"").Lines());
    }

    [Theory]
    [InlineData("\"sku,name,price\"\n\"A1,\"\"Rohr, lang\"\",12.50\"\n\"A2,Bogen,13.50\"", ',', "A1|Rohr, lang|12.50", "A2|Bogen|13.50")]
    [InlineData("\"Nr;Text;Preis\"\n\"A1;Rohr;12,50\"\n\"A2;\"\"Bogen\"\";13,50\"", ';', "A1|Rohr|12,50", "A2|Bogen|13,50")]
    [InlineData("\"Artikel\"\n\"Rohr, lang\"\n\"Bogen, kurz\"", ';', "Rohr, lang", "Bogen, kurz")]
    public void Every_line_may_be_in_quotes_as_a_whole(string text, char delimiter, params string[] lines)
    {
        using var table = Make.Csv(text);
        Assert.Equal((delimiter, 1), (table.Delimiter, table.HeaderRow));
        Assert.Equal(lines, table.Lines());
    }

    [Fact]
    public void A_text_of_millions_of_characters_is_one_cell()
    {
        var text = string.Concat(Enumerable.Repeat("12;34;56\n", 200_000));
        Assert.Equal(["A1", "A2"], Make.Csv($"Nr;Text;Preis\nA1;\"{text}\";12,50\nA2;Bogen;13,50").Rows().Select(row => row.Cells[0].AsText()));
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

        // two whole ones against a damaged one
        using var few = Make.File([.. "Nr;Größe\nA1;T"u8, 0xC3], "list.csv");
        Assert.Equal((TextEncoding.Utf8, 1), (few.Encoding, few.DamagedCharacters));
    }

    [Fact]
    public void Umlauts_of_a_dos_file_are_counted_as_damaged()
    {
        // Dübel, Säge and Bögen in code page 850
        byte[] bytes = [.. "Nr;Text\nA1;D"u8, 0x81, .. "bel\nA2;S"u8, 0x84, .. "ge\nA3;B"u8, 0x94, .. "gen"u8];
        Assert.Equal(3, Make.File(bytes, "list.csv").DamagedCharacters);
        Assert.Equal(3, Make.File(bytes, "list.csv", new ReadOptions { Encoding = TextEncoding.Windows1252 }).DamagedCharacters);
        Assert.Equal(0, Make.Csv("Nr;Text\nA1;„Profi“ Rohr – 5 €", encoding: Make.Windows1252).DamagedCharacters);
    }
}
