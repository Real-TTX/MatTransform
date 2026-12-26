using System.Text;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;

namespace MatTransform.Engine.Tests;

/// <summary>Which row has the names and which character divides the cells. A mistake here costs the first article or shifts every price.</summary>
public sealed class HeaderTests
{
    [Theory]
    [InlineData("F-4410;Kugelhahn;12,50 EUR\nF-4411;Rohrzange;13,50 EUR")]
    [InlineData("F-4410;Kugelhahn;FALKNER;12,50\nF-4411;Rohrzange;PELLIN;13,50")]
    [InlineData("A1;$12.50\nA2;$13.50")]
    [InlineData("F-4410;Kugelhahn;FALKNER;Messing;Stk;4012345678901;12,50\nF-4411;Rohrzange;PELLIN;Stahl;Stk;4012345678918;13,50")]
    [InlineData("4711;Ordner;10\n4712;Locher;20")]
    [InlineData("A1;Ordner;01.01.2027\nA2;Locher;01.02.2027")]
    [InlineData("A1;12,50")]
    [InlineData("F-4410;Kugelhahn\nF-4411;Rohrzange")]
    public void The_first_article_is_no_header(string text) => Assert.Equal(0, Make.Csv(text).HeaderRow);

    [Theory]
    [InlineData("Artikelnr;Bezeichnung;1;10;50\nA1;Rohr;12,50;11,50;10,50\nA2;Bogen;13,50;12,50;11,50")]
    [InlineData("Nr;Text;1;10;100\nA1;x;5;4;3\nA2;y;6;5;4")]
    [InlineData("Nr;2026;2027\nA1;12,50;13,50\nA2;14,50;15,50")]
    [InlineData("Artikel;36;38;40\nSchuh;5;0;2\nStiefel;1;4;3")]
    [InlineData("Nr;Text;01.01.2027\nA1;Rohr;12,50\nA2;Bogen;13,50")]
    [InlineData("Nr;Text\nA1;Rohr\nA2;Bogen")]
    [InlineData("Name;Farbe\nRohr;rot\nBogen;blau")]
    public void Quantities_sizes_and_years_are_names(string text) => Assert.Equal(1, Make.Csv(text).HeaderRow);

    [Theory]
    [InlineData("Lieferant:;Falkner GmbH\nNr;Text;Preis\nA1;Rohr;12,50\nA2;Bogen;13,50", 2)]
    [InlineData("Preisliste;gültig ab;01.01.2027\nNr;Text;Preis\nA1;Rohr;12,50\nA2;Bogen;13,50", 2)]
    [InlineData("Falkner GmbH;Preisliste;Januar;;;;;;\nNr;Text;Preis;Farbe;Maß;Gewicht;Lager;Marke;Notiz\nA1;Rohr;12,50;rot;;;;;\nA2;Bogen;13,50;blau;;;;;", 2)]
    [InlineData("Mindestbestellwert;50 €;\nNr;Text;Preis\nA1;Rohr;12,50\nA2;Bogen;13,50", 2)]
    public void A_title_with_several_cells_is_no_header(string text, int expected) => Assert.Equal(expected, Make.Csv(text).HeaderRow);

    [Theory]
    [InlineData("Nr;Text;Preis;Hinweis\nA1;Rohr;12,50\nA2;Bogen;13,50\nA3;Muffe;14,50;neu\nA4;Kappe;15,50;neu", ';')]
    [InlineData("4711;Rohr 10,5 x 2,0 x 1,5;3,50\n4712;Rohr 12,5 x 2,0 x 1,5;4,50", ';')]
    [InlineData("Nr,Preis\nA1,\"12,50\"\nA2,\"13,50\"", ',')]
    [InlineData("Nr\tText\nA1\tRohr, rot, matt, 10,5\nA2\tBogen, rot, matt, 10,5", '\t')]
    public void Decimal_commas_do_not_divide_cells(string text, char expected) => Assert.Equal(expected, Make.Csv(text).Delimiter);

    [Theory]
    [InlineData("sku,text,price", "A{0},\"Rohr {0}; verzinkt\",{0}.50")]
    [InlineData("sku,text,price", "A{0},Falkner &amp; Co,{0}.50")]
    [InlineData("sku,category,price", "A{0},Garten|Schlauch,{0}.50")]
    [InlineData("sku,text,color,price", "A{0},\"Rohr; verzinkt; {0}\",rot,{0}.50")]
    public void A_character_in_every_text_does_not_divide_cells(string header, string row)
    {
        var table = Make.Csv(header + "\n" + string.Join('\n', Enumerable.Range(1, 9).Select(i => string.Format(System.Globalization.CultureInfo.InvariantCulture, row, i))));
        Assert.Equal((',', 1, 9), (table.Delimiter, table.HeaderRow, table.RowCount));
    }

    [Fact]
    public void Web_pages_and_json_in_a_csv_are_noticed()
    {
        Assert.Equal(ReadProblem.UnknownKind, Make.Fails("<!DOCTYPE html>\n<html><head><title>Login</title></head>\n<body>Bitte anmelden</body></html>"u8.ToArray(), "list.csv"));
        Assert.Equal(ReadProblem.UnknownKind, Make.Fails("<?xml version=\"1.0\"?><!-- x -->\n<!DOCTYPE html PUBLIC \"a\" \"b\"><html/>"u8.ToArray(), "list.xml"));
        using var json = Make.File("""[{"sku":"A1","price":1.5},{"sku":"A2","price":2.5}]"""u8.ToArray(), "list.txt");
        Assert.Equal((FileKind.Json, 2), (json.Kind, json.RowCount));
        Assert.Equal(FileKind.Xml, Make.File("<?xml version=\"1.0\"?><l><a>1</a><a>2</a></l>"u8.ToArray(), "list.csv").Kind);
        Assert.Equal(FileKind.Delimited, Make.Csv("[1];x\n[2];y").Kind);
    }

    [Fact]
    public void A_web_page_inside_of_a_text_is_no_web_page()
    {
        Assert.Equal(2, Make.Json("""[{"nr":"A1","t":"<html><body>Text</body></html>"},{"nr":"A2","t":"x"}]""").RowCount);
        Assert.Equal(2, Make.Xml("<l><a><t><![CDATA[<html><body>Text</body></html>]]></t></a><a><t>x</t></a></l>").RowCount);
    }

    [Fact]
    public void A_zip_without_a_workbook_is_not_called_damaged()
    {
        using var stream = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            using var writer = new StreamWriter(zip.CreateEntry("content.xml").Open());
            writer.Write("<a/>");
        }

        var error = Assert.Throws<ReadException>(() => Make.File(stream.ToArray(), "list.ods"));
        Assert.Equal((ReadProblem.UnknownKind, "ZIP"), (error.Problem, error.Detail));
    }

    [Fact]
    public void An_article_is_not_lost_when_there_is_no_header()
    {
        using var table = Make.Csv("F-4410;Kugelhahn;12,50\nF-4411;Rohrzange;13,50");
        TargetField[] fields = [Make.Field("Column 1"), Make.Field("Column 3", FieldType.Money)];
        Assert.Equal(["F-4410|12.5", "F-4411|13.5"], Make.Run(table, null, null, fields).Lines());
    }
}
