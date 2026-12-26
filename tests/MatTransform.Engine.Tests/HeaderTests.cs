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
    [InlineData("A4711;Ordner;10\n4712;Locher;20\n4713;Hefter;30")]
    [InlineData("KH-12;Kugelhahn;5\n4711;Rohr 3/4;7\nBX9;Muffe 22;0\n1-200-3;Bogen 90;4")]
    [InlineData("4711;Ordner;rot\nKH-12;Locher;blau\nBX9;Hefter;rot\nBX10;Lineal;blau")]
    [InlineData("Kugelhahn;10\nRohr 1/2;20\nRohr 3/4;30\nRohr 3/8;40")]
    [InlineData("Farbe;Set;12,50;8,00\nPinsel;Text;3,50;2,00\nRolle;Bild;4,50;3,00")]
    [InlineData("Falkner;F-10;auf Anfrage\nPellin;P-20;12,50\nFalkner;F-30;13,50")]
    [InlineData("A1;Rohr;12,50\nA2;Bogen;13,50\nNr;Text;Preis\nA3;Muffe;14,50\nA4;Kappe;15,50")] // the header of the next page
    public void The_first_article_is_no_header(string text) => Assert.Equal(0, Make.Csv(text).HeaderRow);

    [Theory]
    [InlineData("Artikelnr;Bezeichnung;1;10;50\nA1;Rohr;12,50;11,50;10,50\nA2;Bogen;13,50;12,50;11,50")]
    [InlineData("Nr;Text;1;10;100\nA1;x;5;4;3\nA2;y;6;5;4")]
    [InlineData("Nr;2026;2027\nA1;12,50;13,50\nA2;14,50;15,50")]
    [InlineData("Artikel;36;38;40\nSchuh;5;0;2\nStiefel;1;4;3")]
    [InlineData("Nr;Text;01.01.2027\nA1;Rohr;12,50\nA2;Bogen;13,50")]
    [InlineData("Nr;Text\nA1;Rohr\nA2;Bogen")]
    [InlineData("Name;Farbe\nRohr;rot\nBogen;blau")]
    [InlineData("Artikel;36;38;40\nSchuh;5;0;2\nStiefel;1;4;9\nSandale;3;2;0")]
    [InlineData("Modell;Farbe;36;38;40;42\nSchuh;rot;1;2;3;4\nStiefel;blau;0;0;5;1")]
    [InlineData(";36;38;40\nSchuh;5;0;2\nStiefel;1;4;3")]
    [InlineData("Nr;Text;1,00;10,00;50,00\nA1;Rohr;12,50;11,50;10,50\nA2;Bogen;13,50;12,50;11,50")]
    [InlineData("Nr;Text;2027;2026\nA1;Rohr;12;11\nA2;Bogen;14;13")]
    [InlineData("Artikel;Farbe;2026;2027\nRohr;rot;auf Anfrage;auf Anfrage\nBogen;blau;12,50;13,50\nMuffe;blau;14,50;15,50")]
    [InlineData("Nr;Text;;Preis\nKH-12;Kugelhahn;Falkner;auf Anfrage\n4711;Rohr;Pellin;12,50\nBX9;Muffe;Falkner;13,50")]
    [InlineData("Nr;Text;;;Preis;\n4711;Rohr;rot;Stahl;12,50;Stk\n4712;Bogen;blau;Stahl;13,50;Stk")]
    [InlineData("Nr;Bezeichnung;Merkmal1;Preis\nS100;Schraube;M8;0,12\nS101;Schraube;M10;0,15\nS102;Mutter;M8;0,05")]
    [InlineData("Artikelnr;Bezeichnung 1;Bezeichnung 2;Preis\n4711;Kupferrohr 15;Stange;12,50\n4712;Kupferrohr 18;Stange;13,50")]
    public void Quantities_sizes_and_years_are_names(string text) => Assert.Equal(1, Make.Csv(text).HeaderRow);

    [Theory]
    [InlineData("Lieferant:;Falkner GmbH\nNr;Text;Preis\nA1;Rohr;12,50\nA2;Bogen;13,50", 2)]
    [InlineData("Preisliste;gültig ab;01.01.2027\nNr;Text;Preis\nA1;Rohr;12,50\nA2;Bogen;13,50", 2)]
    [InlineData("Falkner GmbH;Preisliste;Januar;;;;;;\nNr;Text;Preis;Farbe;Maß;Gewicht;Lager;Marke;Notiz\nA1;Rohr;12,50;rot;;;;;\nA2;Bogen;13,50;blau;;;;;", 2)]
    [InlineData("Mindestbestellwert;50 €;\nNr;Text;Preis\nA1;Rohr;12,50\nA2;Bogen;13,50", 2)]
    [InlineData("Falkner GmbH;Preisliste;Januar\nNr;Text;Preis\nA1;Rohr;12,50\nA2;Bogen;13,50", 2)]
    [InlineData("Lieferant:;Falkner GmbH\nNr;Preis\nA1;12,50\nA2;13,50", 2)]
    [InlineData("Kundennummer;10012345\nNr;Preis\nA1;12,50\nA2;13,50", 2)]
    [InlineData("Kundennummer;10012345;\nNr;EAN;Preis\nA1;4012345678901;12,50\nA2;4012345678918;13,50", 2)]
    [InlineData("Stand;01.01.2027;\nNr;gültig ab;Preis\nA1;01.01.2027;12,50\nA2;01.02.2027;13,50", 2)]
    [InlineData("Mindestbestellwert;50,00;\nNr;Preis;Text\nA1;12,50;Rohr\nA2;13,50;Bogen", 2)]
    [InlineData("Artikel;Artikel;Preise;Preise\nNr;Text;netto;brutto\nA1;Rohr;12,50;14,88\nA2;Bogen;13,50;16,07", 2)]
    [InlineData("Artikel;;Preise;\nNr;Text;netto;brutto\nA1;Rohr;12,50;14,88\nA2;Bogen;13,50;16,07", 2)]
    [InlineData("Lieferant;Datum;\nFalkner;01.01.2027;\nGerät;Händler;Endkunde\nKugelhahn;12,50;15,90\nRohr;13,50;16,90", 3)]
    public void A_title_with_several_cells_is_no_header(string text, int expected) => Assert.Equal(expected, Make.Csv(text).HeaderRow);

    /// <summary>The price of the dealer and the one of the shop rise from left to right like sizes, but they do so in every row.</summary>
    [Theory]
    [InlineData("Modell;S;M;L\nTyp 1;19,90;21,90;23,90\nTyp 2;29,90;31,90;33,90\nShirt;9,90;10,90;11,90", 1)]
    [InlineData("Produkt;Händler;Endkunde\nTyp 1;8,50;12,90\nTyp 2;9,50;13,90\nTyp 3;10,50;15,90", 1)]
    [InlineData("Produkt;Händler;Endkunde\nHantel 2 kg;9,90;14,90\nSpringseil;4,90;7,90\nGewicht 5 kg;13,90;21,90\nBalance-Board;5,90;8,90\nMatte;12,50;19,90", 1)]
    [InlineData("Was;Klein;Mittel;Groß\nFarbe 1;5,00;9,00;15,00\nFarbe 2;6,00;10,00;16,00\nPinsel;2,00;3,00;4,00", 1)]
    [InlineData("Modell 5;8,50;12,90\nModell 6;9,50;13,90\nModell 7;10,50;15,90", 0)]
    [InlineData("Modell 1;5;7\nModell 2;3;9\nModell 3;4;4", 0)]
    public void An_article_called_like_a_column_is_no_header(string text, int expected) => Assert.Equal(expected, Make.Csv(text).HeaderRow);

    /// <summary>However many names the header of the next page or of another table has, the articles above it stay in the list.</summary>
    [Theory]
    [InlineData("Artikel;Bezeichnung;Preis\nKugelhahn 1/2;Messing;12,50\nRohr;Kupfer;13,50\nSeite 2;;\nArtikel;Bezeichnung;Preis;Einheit\nMuffe;Kupfer;14,50;Stk\nKappe 10 mm;Messing;15,50;Stk", 6)]
    [InlineData("Artikel;Preis\nKugelhahn 1/2;12,50\nRohr;13,50\n\nArtikel;Preis;Bestand\nMuffe;14,50;5\nKappe 10 mm;15,50;6", 5)]
    [InlineData("Nr;Preis\nA1;12,50\nA2;13,50\nA3;14,50\n\nNr;Text;Preis;Bestand;Einheit\nB1;Muffe;14,50;5;Stk\nB2;Kappe;15,50;6;Stk", 6)]
    [InlineData("Art.-Nr.;Bezeichnung;Preis\n4711;Rohr;12,50\nRO-20;Rohr;13,50\nX;Rohr;14,50\nArt.-Nr.;Bezeichnung;Material;Preis\nBO90;Bogen;Messing;2,50\nKLEBER;Kleber;Kunststoff;4,50", 6)]
    [InlineData("Nr;Text;Preis\nA1;Rohr;12,50\n\nArt.-Nr.;Bezeichnung;Listenpreis;Bestand;Einheit\nB1;Muffe;14,50;5;Stk\nB2;Kappe;15,50;6;Stk", 4)]
    public void Another_header_further_down_takes_no_articles_away(string text, int rows)
    {
        using var table = Make.Csv(text);
        Assert.Equal((1, rows), (table.HeaderRow, table.RowCount));
    }

    [Theory]
    [InlineData("Nr;Text;Preis;Hinweis\nA1;Rohr;12,50\nA2;Bogen;13,50\nA3;Muffe;14,50;neu\nA4;Kappe;15,50;neu", ';')]
    [InlineData("4711;Rohr 10,5 x 2,0 x 1,5;3,50\n4712;Rohr 12,5 x 2,0 x 1,5;4,50", ';')]
    [InlineData("Nr,Preis\nA1,\"12,50\"\nA2,\"13,50\"", ',')]
    [InlineData("Nr\tText\nA1\tRohr, rot, matt, 10,5\nA2\tBogen, rot, matt, 10,5", '\t')]
    [InlineData("Nr;Text;Preis\nA1;Rohr;12,50\nA2;Bogen;13,50\n\nPreise in Euro, ohne MwSt.\nLieferung ab Werk, unverpackt.\nZahlung in 30 Tagen, 2,5 % Skonto.\nAGB, Stand Januar.\nDruckfehler, Irrtum vorbehalten.", ';')]
    public void Decimal_commas_do_not_divide_cells(string text, char expected) => Assert.Equal(expected, Make.Csv(text).Delimiter);

    [Theory]
    [InlineData("sku,text,price", "A{0},\"Rohr {0}; verzinkt\",{0}.50")]
    [InlineData("sku,text,price", "A{0},Falkner &amp; Co,{0}.50")]
    [InlineData("sku,category,price", "A{0},Garten|Schlauch,{0}.50")]
    [InlineData("sku,text,color,price", "A{0},\"Rohr; verzinkt; {0}\",rot,{0}.50")]
    [InlineData("sku, text, price", "A{0}, Rohr; verzinkt, {0}.50")]
    [InlineData("sku, category, price", "A{0}, Garten|Schlauch, {0}.50")]
    public void A_character_in_every_text_does_not_divide_cells(string header, string row)
    {
        var table = Make.Csv(header + "\n" + string.Join('\n', Enumerable.Range(1, 9).Select(i => string.Format(System.Globalization.CultureInfo.InvariantCulture, row, i))));
        Assert.Equal((',', 1, 9), (table.Delimiter, table.HeaderRow, table.RowCount));
    }

    [Fact]
    public void The_end_of_an_html_entity_does_not_divide_cells() =>
        Assert.Equal(["A1|D&uuml;bel|1.50", "A2|D&uuml;bel|2.50", "A3|B&#246;gen|3.50"], Make.Csv("A1,D&uuml;bel,1.50\nA2,D&uuml;bel,2.50\nA3,B&#246;gen,3.50").Lines());

    [Theory]
    [InlineData("Artikel\nRohr, lang\nRohr, kurz\nMuffe, rot")]
    [InlineData("Artikel\nRohr\nBogen, lang\nMuffe\nKappe")]
    public void A_list_with_one_column_may_have_commas(string text)
    {
        using var table = Make.Csv(text);
        Assert.Equal(["Artikel"], table.Names());
        Assert.Equal(text.Split('\n')[1..], table.Lines());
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
