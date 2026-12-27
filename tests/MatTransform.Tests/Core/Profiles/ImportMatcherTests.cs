using MatTransform.Core.Profiles;

namespace MatTransform.Tests.Core.Profiles;

/// <summary>A supplier is recognised or not. A guess would send a list out under the wrong name.</summary>
public sealed class ImportMatcherTests
{
    private static readonly string[] Six = ["Artikel-Nr.", "Bezeichnung", "EAN", "Netto-EK", "VPE", "Bestand"];
    private static readonly KnownSupplier Falkner = new(1, Six, "falknerpreise");
    private static readonly KnownSupplier Pellin = new(2, ["sku", "title", "price", "stock", "colour"], "pellin");

    [Theory]
    [InlineData("the same columns", "Artikel-Nr.;Bezeichnung;EAN;Netto-EK;VPE;Bestand", 1L)]
    [InlineData("in another order and written another way", "bestand;ean;ARTIKEL-NR.;Netto-EK;VPE;Bezeichnung", 1L)]
    [InlineData("one is missing", "Artikel-Nr.;Bezeichnung;EAN;VPE;Bestand", 1L)]
    [InlineData("one is called something else", "Artikel-Nr.;Bezeichnung;EAN;EK netto;VPE;Bestand", 1L)]
    [InlineData("two are missing", "Artikel-Nr.;Bezeichnung;EAN;Bestand", null)]
    [InlineData("some new ones", "Artikel-Nr.;Bezeichnung;EAN;Netto-EK;VPE;Bestand;Farbe;Marke", 1L)]
    [InlineData("most of it is unknown", "Artikel-Nr.;Bezeichnung;EAN;Netto-EK;VPE;Bestand;a;b;c;d;e;f;g", null)]
    [InlineData("three ordinary names", "Artikel-Nr.;Bezeichnung;EAN", null)]
    [InlineData("nothing of it", "code;name;cost;size", null)]
    public void By_the_columns(string why, string columns, long? expected) => Assert.True(expected == Find(columns, "x.csv", Falkner, Pellin), why);

    [Fact]
    public void Of_two_suppliers_with_the_same_headings_the_name_of_the_file_decides_or_nobody()
    {
        var other = Falkner with { Id = 3, FileStem = "tannhof" };
        var columns = string.Join(';', Six);
        Assert.Null(Find(columns, "januar.csv", Falkner, other));
        Assert.Equal(3, Find(columns, "Tannhof 2027-02.csv", Falkner, other));
        Assert.Equal(1, Find(columns, "falkner_preise_7.csv", Falkner, other));
        Assert.Null(Find(columns, "tannhof.csv", Falkner with { FileStem = "tannhof" }, other));
        Assert.Null(Find(columns, "pellin.csv", Falkner, other, Pellin)); // the name of somebody whose columns these are not
    }

    [Fact]
    public void A_list_with_few_names_or_none_needs_the_name_of_the_file_and_all_columns()
    {
        var plain = new KnownSupplier(4, ["Column 1", "Column 2", "Column 3"], "lindvogel");
        Assert.Equal(4, Find("Column 1;Column 2;Column 3", "lindvogel-3.csv", Falkner, plain));
        Assert.Null(Find("Column 1;Column 2;Column 3", "preise.csv", Falkner, plain));
        Assert.Null(Find("Column 1;Column 2", "lindvogel-3.csv", Falkner, plain));
        Assert.Null(Find("Column 1;Column 2;Column 3", "eks.csv", plain with { FileStem = "eks" })); // three letters
        Assert.Null(Find("a;b", "4711.csv", new KnownSupplier(5, ["a", "b"], null)));
    }

    [Fact]
    public void Nobody_is_recognised_where_nobody_is_known()
    {
        Assert.Null(Find(string.Join(';', Six), "falkner_preise.csv"));
        Assert.Null(Find(string.Join(';', Six), "falkner_preise.csv", new KnownSupplier(1, [], "falknerpreise")));
    }

    private static long? Find(string columns, string file, params KnownSupplier[] suppliers) => ImportMatcher.Find(columns.Split(';'), file, suppliers)?.Id;
}
