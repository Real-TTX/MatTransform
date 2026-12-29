using System.Text.Json;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Tests;

public sealed class MappingTests
{
    private static readonly SameNameEntry SameName = new();

    private static string Suggest(string columns, string fields, params VocabularyEntry[] words) => string.Join(", ", MappingSuggester
        .Suggest(columns.Split(';'), [.. fields.Split(';').Select(name => new TargetField(name, name, name, FieldType.Text))], words)
        .Select(suggestion => $"{suggestion.FieldId}={suggestion.Column}"));

    [Theory]
    [InlineData("Artikel-Nr.;Text", "Nummer", "Art*Nr*", "Nummer=Artikel-Nr.")]
    [InlineData("Nr. des Artikels", "Nummer", "Art*Nr*", "Nummer=Nr. des Artikels")]
    [InlineData("Artikelnummer", "Nummer", "Art*Nr*", "Nummer=Artikelnummer")]
    [InlineData("VPE;VPE Einheit", "Packung", "vpe", "Packung=VPE")]
    [InlineData("VPE Einheit", "Packung", "vpe", "")]
    [InlineData("Größe", "Mass", "groesse", "Mass=Größe")]
    [InlineData("Text", "Mass", "*", "")]
    [InlineData("Projektpreis;EK netto pro Stück", "Einkauf", "EK*", "Einkauf=EK netto pro Stück")]
    [InlineData("Name;Mengeneinheit", "Einheit", "ME*", "Einheit=Mengeneinheit")]
    [InlineData("Hersteller-Art.-Nr.;Artikelnummer", "Bestellung", "Art*Nr*", "Bestellung=Artikelnummer")]
    [InlineData("Listenpreis;Preisgruppe", "Preis", "*preis", "Preis=Listenpreis")]
    [InlineData("Verkaufspreis;VE Stück", "Packung", "VE*", "Packung=VE Stück")]
    [InlineData("Menge;Mengeneinheit", "Einheit", "ME*", "")]
    [InlineData("Preiseinheit;Preis netto EUR", "Preis", "Preis*", "Preis=Preis netto EUR")]
    [InlineData("EK alt;EK netto", "Einkauf", "EK*", "")]
    [InlineData("Bezeichnung 10;Bezeichnung 2;Bezeichnung 1", "Text", "Bez*", "Text=Bezeichnung 1")]
    [InlineData("Lieferantenname;Name", "Text", "*name", "Text=Name")]
    [InlineData("Price $;Price €", "Preis", "price", "")]
    [InlineData("EK €", "Einkauf", "EK", "Einkauf=EK €")]
    public void Words_of_the_dictionary(string columns, string field, string word, string expected) => Assert.Equal(expected, Suggest(columns, field, new WordEntry(word, field)));

    [Fact]
    public void The_upper_entry_wins()
    {
        Assert.Equal("Name=Bezeichnung, Zusatz=Name", Suggest("Bezeichnung;Name", "Name;Zusatz", new WordEntry("Bezeichnung", "Name"), new WordEntry("Name", "Zusatz"), SameName));
        Assert.Equal("Name=Name", Suggest("Bezeichnung;Name", "Name;Zusatz", SameName, new WordEntry("Bezeichnung", "Name"), new WordEntry("Name", "Zusatz")));
    }

    /// <summary>A sign tells two columns apart that are called the same otherwise.</summary>
    [Theory]
    [InlineData("Price $;Price €;Price £", "Price", "")]
    [InlineData("Price $;Price €", "Price €", "Price €=Price €")]
    [InlineData("Price $;Price €;Price", "Price", "Price=Price")]
    [InlineData("Rabatt €", "Rabatt %", "")]
    [InlineData("Rabatt €", "Rabatt", "Rabatt=Rabatt €")]
    [InlineData("Rabatt in EUR", "Rabatt %", "")]
    [InlineData("Breite (B);Höhe (H)", "Höhe;Breite", "Höhe=Höhe (H), Breite=Breite (B)")]
    public void The_same_name(string columns, string fields, string expected) => Assert.Equal(expected, Suggest(columns, fields, SameName));

    [Fact]
    public void Similar_names_may_be_the_technical_ones()
    {
        TargetField[] fields = [new("1", "Gewicht", "weight", FieldType.Number), new("2", "Artikelnummer", "item_number", FieldType.Text)];
        Assert.Equal([("1", "Weight (kg)"), ("2", "Item #")], MappingSuggester.Suggest(["Item #", "Weight (kg)"], fields, []).Select(suggestion => (suggestion.FieldId, suggestion.Column)));
    }

    [Theory]
    [InlineData("Marke des Artikels", "Marke", "Marke=Marke des Artikels")]
    [InlineData("Beschreibng", "Beschreibung", "Beschreibung=Beschreibng")]
    [InlineData("Hersteller-Nr.", "Herstellernummer", "Herstellernummer=Hersteller-Nr.")]
    [InlineData("HerstellerNr", "Herstellernummer", "Herstellernummer=HerstellerNr")]
    [InlineData("Preis", "Preis netto", "Preis netto=Preis")]
    [InlineData("Preis EUR", "Preis netto", "Preis netto=Preis EUR")]
    [InlineData("Preis;UVP", "Preis netto", "Preis netto=Preis")]
    [InlineData("Preis EUR;Rabatt %", "Preis netto", "")]
    [InlineData("Preis brutto", "Preis netto", "")]
    [InlineData("Unit price", "Net price", "Net price=Unit price")]
    [InlineData("Gewicht netto", "Preis netto", "")]
    [InlineData("VK10", "VK1", "")]
    [InlineData("VPE", "UVP", "")]
    [InlineData("Warengruppen-Code", "Warengruppe", "")]
    [InlineData("EK-Preis", "VK-Preis", "")]
    [InlineData("EK netto", "VK netto", "")]
    [InlineData("Height", "Weight", "")]
    [InlineData("Marge", "Marke", "")]
    [InlineData("Gewicht (g)", "Gewicht (kg)", "")]
    [InlineData("Länge in mm", "Länge in cm", "")]
    [InlineData("Max. Menge", "Min. Menge", "")]
    [InlineData("Maximalmenge", "Minimalmenge", "")]
    [InlineData("Preis B", "Preis A", "")]
    [InlineData("Art.-Nr.;Marke;Hersteller-Artikelnummer", "Artikelnummer", "Artikelnummer=Art.-Nr.")]
    [InlineData("Artikelnr.;Lieferant Artikelnummer", "Artikelnummer", "Artikelnummer=Artikelnr.")]
    [InlineData("Hersteller-Artikelnummer;EAN", "Hersteller", "")]
    [InlineData("Unit price;Price valid from", "Price", "Price=Unit price")]
    [InlineData("Listenpreis;Preis gültig ab", "Preis", "")]
    [InlineData("EK Rabatt", "EK", "")]
    [InlineData("Preis je Hundert", "Preis", "")]
    [InlineData("Brand Name;Description", "Name", "")]
    [InlineData("EAN Karton", "EAN", "")]
    [InlineData("EK-Preis;VK-Preis", "Preis", "")]
    [InlineData("Preis/kg", "Preis", "")]
    [InlineData("Preis €/l;Preis netto", "Preis", "Preis=Preis netto")]
    [InlineData("Gewicht/m", "Gewicht", "")]
    [InlineData("Gewicht/kg", "Gewicht", "Gewicht=Gewicht/kg")]
    [InlineData("Wandstärke (mm)", "Wandstärke", "Wandstärke=Wandstärke (mm)")]
    [InlineData("Fläche in m²", "Fläche in m", "")]
    [InlineData("Price unit;Price", "Unit price", "Unit price=Price")]
    [InlineData("Weight unit", "Unit weight", "")]
    [InlineData("Stück pro Karton", "Karton pro Stück", "")]
    [InlineData("Code EAN", "EAN Code", "EAN Code=Code EAN")]
    [InlineData("Lieferant Artikel", "Lieferant", "")]
    [InlineData("Manufacturer Item", "Manufacturer", "")]
    [InlineData("Bezeichnung Artikel", "Bezeichnung", "Bezeichnung=Bezeichnung Artikel")]
    [InlineData("Hersteller-Artikelnummer", "Herstellernummer", "Herstellernummer=Hersteller-Artikelnummer")]
    [InlineData("Lieferart", "Lieferant", "")]
    [InlineData("Lagerort", "Lagerart", "")]
    [InlineData("Bezeichnugn", "Bezeichnung", "Bezeichnung=Bezeichnugn")]
    [InlineData("Mindestmemge", "Mindestmenge", "Mindestmenge=Mindestmemge")]
    [InlineData("EAN-Nr.", "EAN", "EAN=EAN-Nr.")]
    [InlineData("GTIN/EAN-Code", "EAN", "EAN=GTIN/EAN-Code")]
    [InlineData("EAN13", "EAN", "EAN=EAN13")]
    [InlineData("EK-Preis;VK-Preis", "EK;VK", "EK=EK-Preis, VK=VK-Preis")]
    [InlineData("Preis inkl. MwSt.;Preis exkl. MwSt.", "Preis", "")]
    [InlineData("Einkaufspreis;EK-Preis;UVP", "Einkaufspreis;VK-Preis;UVP", "Einkaufspreis=Einkaufspreis, UVP=UVP")]
    public void Similar_names(string column, string field, string expected) => Assert.Equal(expected, Suggest(column, field));

    [Fact]
    public void A_column_is_proposed_only_once() => Assert.Equal("Preis=Preis", Suggest("Preis", "Preis;Preis netto;Preis brutto", SameName));

    [Fact]
    public void A_profile_survives_storing()
    {
        var profile = new Profile
        {
            Reading = new ReadOptions { Kind = FileKind.Excel, List = "Preise", HeaderRow = 3 },
            Numbers = NumberStyle.German,
            RowRules = [new DropWhen(new Condition("Nr", Comparison.IsEmpty)), new FillFromAbove("Gruppe") { Off = true }, new DropRepeated("Nr", Occurrence.Last) { Title = "Eine Nummer, eine Zeile" }],
            SharedSteps = [new SharedStep("s1", new TidySpaces())],
            Fields =
            [
                new FieldMapping("preis", "Händlerpreis")
                {
                    Steps = [new RemoveText("€"), new ReadNumber(NumberStyle.German), new Calculate(Calculation.PlusPercent, 2.5m), new RoundTo(2), new KeepBetween(0, null), new WhenEmpty("0")],
                    WithoutShared = ["s1"],
                },
                new FieldMapping("marke", "Marke") { Steps = [new Translate([new WordPair("FALKNER", "Falkner")]), new SavedSteps("Marken")] },
            ],
            ResultRules = [new SortTiers([new Tier("ab2", "p2")]), new ReportHigher(["preis"], "uvp"), new KeepWhen(new Condition("preis", Comparison.IsGreater, "0"))],
        };
        var json = JsonSerializer.Serialize(profile, Profile.Json);
        var again = JsonSerializer.Deserialize<Profile>(json, Profile.Json)!;
        Assert.Equal(json, JsonSerializer.Serialize(again, Profile.Json));
        Assert.Equal(new KeepBetween(0, null), again.Fields[0].Steps[4]);
        Assert.Contains("Händlerpreis", json, StringComparison.Ordinal);
    }
}
