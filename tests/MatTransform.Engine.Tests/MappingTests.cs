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
    public void Words_of_the_dictionary(string columns, string field, string word, string expected) => Assert.Equal(expected, Suggest(columns, field, new WordEntry(word, field)));

    [Fact]
    public void The_upper_entry_wins()
    {
        Assert.Equal("Name=Bezeichnung, Zusatz=Name", Suggest("Bezeichnung;Name", "Name;Zusatz", new WordEntry("Bezeichnung", "Name"), new WordEntry("Name", "Zusatz"), SameName));
        Assert.Equal("Name=Name", Suggest("Bezeichnung;Name", "Name;Zusatz", SameName, new WordEntry("Bezeichnung", "Name"), new WordEntry("Name", "Zusatz")));
    }

    [Theory]
    [InlineData("Marke des Artikels", "Marke", "Marke=Marke des Artikels")]
    [InlineData("Beschreibng", "Beschreibung", "Beschreibung=Beschreibng")]
    [InlineData("Hersteller-Nr.", "Herstellernummer", "Herstellernummer=Hersteller-Nr.")]
    [InlineData("HerstellerNr", "Herstellernummer", "Herstellernummer=HerstellerNr")]
    [InlineData("Preis", "Preis netto", "Preis netto=Preis")]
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
