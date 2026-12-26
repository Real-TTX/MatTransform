using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Tests;

/// <summary>A delimiter too many moves every price behind it, and a missing one or a line break in a text cuts a price off. Lines that only look unusual must not be held back.</summary>
public sealed class RowLengthTests
{
    [Theory]
    [InlineData("Nr;Text;Preis;Hinweis\nA1;Rohr;12,50;\nA2;Bogen 1;2;13,50;\nA3;Muffe;14,50;neu", 3)]
    [InlineData("Nr;Text;Preis;Hinweis\nA1;Rohr;12,50;neu\nA2;Bogen 1;2;13,50;neu\nA3;Muffe;14,50;neu", 3)]
    [InlineData("Nr;Text;Preis;\nA1;Rohr;12,50;\nA2;Bogen;;13,50;\nA3;Muffe;14,50;", 3)]
    [InlineData("sku,name,price,note\nA1,Pipe,1,249.50,\nA2,Elbow,13.50,\nA3,Tee,14.50,new", 2)]
    [InlineData("Nr;Text;EK;VK\nA1;Rohr;12,50;15,50\nA2;Bogen;lang;13,50;;\nA3;Muffe;14,50;16,50", 3)]
    [InlineData("Nr;Text;Preis\nA1;Rohr;12,50\nA2;Bogen 1;2;auf Anfrage\nA3;Muffe;14,50", 3)]
    [InlineData("Nr;Text;Preis\nA1;Rohr;12,50;Stk\nA2;Bogen 1;2;13,50;Stk\nA3;Muffe;14,50;Stk\nA4;Kappe;15,50;Stk", 3)]
    [InlineData("Nr;Text;Farbe\nA1;Rohr;rot\nA2;Bogen;lang;blau\nA3;Muffe;rot", 3)]
    [InlineData("Nr;Text;Preis;Einheit\nA1;Rohr;12,50;Stk\nA2;Bogen;13,50;lang;Stk\nA3;Muffe;14,50;Stk", 3)]
    [InlineData("Nr;Text;Preis;Bestand\nA1;Rohr;12,50;5\nA2;Bogen 1;2;13,50;7\nA3;Muffe;14,50;6", 3)]
    [InlineData("Nr;Text;Preis;Einheit\nA1;Rohr;12,50;Stk\nA2;Bogen;lang;auf Anfrage;Stk\nA3;Muffe;14,50;Stk", 3)]
    public void A_line_whose_values_have_moved_is_held_back(string text, int row)
    {
        using var table = Make.Csv(text);
        Assert.Equal([row], table.Rows().Where(line => line.TooManyCells).Select(line => line.Number));
        Assert.Equal([ProblemCode.TooManyCells], Make.Run(table).Codes());
    }

    [Theory]
    [InlineData("Nr;Text;Preis\nA1;Rohr;12,50\nA2;Bogen;13,50;neu\nA3;Muffe;14,50;ab 10 Stück 12,00\nA4;Kappe;auf Anfrage;neu\nA5;Ring;15,50\nA6;Hahn;16,50\nA7;Hahn;16,50")]
    [InlineData("Nr;Text;Preis\nA1;Rohr;12,50;\nA2;Bogen;13,50;solange der Vorrat reicht\nA3;Muffe;14,50;\nA4;Kappe;15,50;Auslauf\nA5;Ring;16,50;")]
    [InlineData("A1;Rohr;12,50\nA2;Bogen;13,50;neu\nA3;Muffe;14,50\nA4;Kappe;15,50;neu\nA5;Ring;16,50")]
    [InlineData("Nr;Text;Menge;Preis\n4711;Rohr;5;12,50\nKH-12;Bogen;;13,50;;\n4712;Muffe;5;13;;\n4713;Kappe;5;14,50\n4714;Hahn;5;14,50\n4715;Hahn;5;14,50")]
    [InlineData("Nr;Text;Preis\nA1;Rohr;12,50;a.jpg;b.jpg\nA2;Bogen;13,50;a.jpg;b.jpg\nA3;Muffe;14,50;a.jpg;b.jpg;c.jpg\nA4;Kappe;15,50;a.jpg;b.jpg;c.jpg;d.jpg")]
    [InlineData("Nr;Text;Preis;Einheit\nA1;Rohr;12,50;Stk\nA2;Bogen;13,50;Stk;neu\nA3;Muffe;14,50;Stk\nA4;Kappe;15,50;Stk")]
    [InlineData("A1;Rohr;12,50;Stk\nA2;Bogen;13,50;Stk;neu\nA3;Muffe;14,50;Stk\nA4;Kappe;15,50;Stk")]
    [InlineData("sku,name,stock,price\nA1,Pipe,10,25,\nA2,Elbow,5,30,\nA3,Tee,12,45,\nA4,Cap,0,15,")]
    [InlineData("sku,name,price,stock\nA1,Pipe,25,10,\nA2,Elbow,30,5,\nA3,Tee,45,12,")]
    [InlineData("sku,name,width,height,price\nA1,Frame,20,30,4.95,new\nA2,Frame,30,40,5.95,\nA3,Frame,40,50,7.95,sale")]
    [InlineData("\"sku\",\"name\",\"width\",\"height\",\"price\"\n\"A1\",\"Frame\",\"20\",\"30\",\"4,95\",\n\"A2\",\"Frame\",\"30\",\"40\",\"5,95\",")]
    [InlineData("Nr;Name;36;37;UVP\nBT10;Stiefel;9;6;178,13\nBT11;Halbschuh;;3;88,10;Auslauf\nBT12;Sandale;2;6;78,20\nBT13;Sneaker;2;4;98,20;neu")]
    [InlineData("Nr;Name;Gruppe;Preis\nA1;Rohr;01;12,50\nA2;Bogen;C3;13,50;neu\nA3;Muffe;02;14,50\nA4;Kappe;01;15,50")]
    [InlineData("Nr;Name;Preis;Gruppe\nA1;Rohr;160,07;C3\nA2;Bogen;177;C3;neu\nA3;Muffe;14,50;C3")]
    [InlineData("Nr;Name;Preis;Gruppe\nA1;Rohr;12,50;02;neu\nA2;Bogen;13,50;C3\nA3;Muffe;14,50;A\nA4;Kappe;15,50;02;neu")]
    [InlineData("Nr;Name;Preis;Lieferzeit\nA1;Rohr;12,50;sofort\nA2;Bogen;13,50;14 Tage;neu\nA3;Muffe;14,50;sofort")]
    [InlineData("Nr;Name;Preis;Gruppe\nA1;Rohr;12,50;Rohre\n;Bögen;;\nA2;Bogen;13,50;Bögen;neu\n;Muffen;;\n;Kappen;;\nA3;Kappe;14,50;Kappen")]
    public void Notes_and_empty_cells_at_the_end_do_no_harm(string text) => Assert.Empty(Make.Run(Make.Csv(text)).Codes());

    [Fact]
    public void Prices_that_the_comma_has_cut_are_held_back()
    {
        Assert.Equal([2, 3, 4], Held("sku,name,price\nA1,Rohr,12,50\nA2,Bogen,13,90\nA3,Muffe,14,00"));
        Assert.Equal([2, 4], Held("sku,name,price\nA1,Rohr,12,50\nA2,Bogen,13\nA3,Muffe,14,00"));
        Assert.Equal([2, 3, 4], Held("sku,name,price\nA1,Pipe,1,249.50\nA2,Elbow,1,350.00\nA3,Tee,2,100.00"));

        // "Hinweis" with 50 below it, and more than one price
        Assert.Equal([2, 3], Held("sku,name,price,Hinweis\nA1,Rohr,12,50,\nA2,Bogen,13,90,neu"));
        Assert.Equal([2, 3], Held("sku,name,Bestand,VPE,Hinweis,EK,VK\nA1,Rohr,10,5,neu,12,50,15,90\nA2,Bogen,7,10,,13,90,16"));
        Assert.Equal([2, 3], Held("sku,name,price,stock,unit\nA1,Rohr,12,50,7,Stk\nA2,Bogen,13,90,10,Stk"));

        // without a header only cents like 05 are a proof
        Assert.Equal([1, 2], Held("A1,Rohr,12,50\nA2,Bogen,13,05"));
        Assert.Empty(Held("A1,Rohr,12,50\nA2,Bogen,13,40"));

        // whoever has set the comma by hand has seen the cells
        Assert.Empty(Held("sku,name,stock\nA1,Rohr,12,50\nA2,Bogen,13,90\nA3,Muffe,14,00", new ReadOptions { Delimiter = ',' }));
    }

    [Theory]
    [InlineData("Nr;Text;Menge;Preis\nA1;Rohr;10;12,50\nA2;Bogen 5;13,50\nA3;Muffe;10;14,50", 3)]
    [InlineData("Nr;Text;Menge;Preis;\nA1;Rohr;10;12,50;\nA2;Bogen 5;13,50;\nA3;Muffe;10;14,50;", 3)]
    [InlineData("Nr;Text;EK;VK;Einheit\nA1;Rohr;12,50;15,50;Stk\nA2;13,50;16,50;Stk\nA3;Muffe;14,50;17,50;Stk", 3)]
    [InlineData("Nr;Text;Preis;Hinweis\nA1;Rohr;12,50;solange\nder Vorrat reicht\nA2;Bogen;13,50;neu\nA3;Muffe;14,50;neu", 3)]
    [InlineData("Nr;Text;Farbe\nA1;Rohr;rot\nA2;Bogen\nA3;Muffe;rot", 3)]
    public void A_line_that_ends_too_early_has_a_hint(string text, int row)
    {
        var finding = Assert.Single(Make.Run(Make.Csv(text)).Check().Findings);
        Assert.Equal((ProblemCode.TooFewCells, false), (finding.Code, finding.Blocks));
        Assert.Equal([row], finding.FirstRows);
    }

    [Theory]
    [InlineData("Nr;Text;Preis;Hinweis\nA1;Rohr;12,50\nA2;Bogen;13,50;neu\nA3;Muffe;14,50")]
    [InlineData("Nr;Text;Menge;Preis\nA1;Rohr;10;12,50\nA2;Bogen\nA3;Muffe\nA4;Kappe;10;14,50\nA5;Ring;10;15,50")]
    public void Programs_may_leave_out_empty_cells_at_the_end(string text) => Assert.Empty(Make.Run(Make.Csv(text)).Codes());

    [Fact]
    public void A_row_that_a_line_break_has_cut_is_one_row_with_a_hint()
    {
        using var table = Make.Csv("Nr;Text;Preis\r\nA1;Rohr\nverzinkt;12,50\r\nA2;Bogen;13,50\r\nA3;Muffe;14,50\r\n");
        Assert.Equal(["A1|Rohr\nverzinkt|12,50", "A2|Bogen|13,50", "A3|Muffe|14,50"], table.Lines());
        Assert.Equal([ProblemCode.TooFewCells], Make.Run(table).Codes());

        // the lines below belong to other articles, or are none
        Assert.Equal(["A1|Rohr|", "A2|12,50|", "A3|Muffe|14,50"], Make.Csv("Nr;Text;Preis\nA1;Rohr\nA2;12,50\nA3;Muffe;14,50").Lines());
        Assert.Equal(["Rohre||", "A1|Rohr|12,50", "Bögen||", "A2|Bogen|13,50"], Make.Csv("Nr;Text;Preis\nRohre\nA1;Rohr;12,50\nBögen\nA2;Bogen;13,50").Lines());
    }

    /// <summary>The number of an article may be a word, and then nothing but the cells behind it say whether the line goes on.</summary>
    [Theory]
    [InlineData("Nr;Text;Lieferzeit\nA1;Rohr;3 Tage\nA2;Bogen\nSET;Muffensatz\nA3;Muffe;5 Tage\nA4;Kappe;5 Tage")]
    [InlineData("Nr;Text;Preis;Hinweis\nA1;Rohr;12,50;neu\nA2;Bogen\nSET;Muffensatz;19,90\nA3;Muffe;14,50;neu\nA4;Kappe;15,50;alt\nA5;Deckel;16,50;neu")]
    [InlineData("Artikel;Bezeichnung;Farbe\nKH-12;Kugelhahn;rot\nKH-14;Kugelhahn\nKH Set gross;Satz\nKH-15;Kugelhahn;blau")]
    public void Two_short_rows_are_not_one(string text) =>
        Assert.Equal(text.Split('\n')[1..], Make.Csv(text).Rows().Select(row => string.Join(';', row.Cells.Select(cell => cell.AsText())).TrimEnd(';')));

    private static IEnumerable<int> Held(string text, ReadOptions? options = null) => Make.Csv(text, options).Rows().Where(row => row.TooManyCells).Select(row => row.Number);
}
