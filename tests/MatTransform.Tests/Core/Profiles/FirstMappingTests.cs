using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Seed;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;
using MatTransform.Tests.Support;

namespace MatTransform.Tests.Core.Profiles;

/// <summary>What a new profile begins with, and values that somebody types.</summary>
public sealed class FirstMappingTests
{
    static FirstMappingTests() => AllTexts.Load();

    private static readonly TargetField Price = new("price", "Preis", "price", FieldType.Money);

    [Theory]
    [InlineData(true, "2,49 €", "12,90 €", "1.249,00 €")]
    [InlineData(false, "2,49", "12,90", "1.249,00")]
    [InlineData(false, "auf Anfrage", "Tagespreis")]
    [InlineData(true, "auf Anfrage", "2,49 €", "3,10 €")]
    public void The_first_number_is_only_taken_when_that_helps(bool added, params string[] samples) =>
        Assert.Equal(added, FirstMapping.StepsFor(Price, [.. samples.Select(text => new FoundSample(text))]) is [FirstNumber]);

    [Fact]
    public void Usual_headers_find_their_fields()
    {
        var target = SampleTarget.Target("de");
        string[] names = ["Artikel-Nr.", "Bezeichnung", "Händlerpreis netto", "UVP inkl. MwSt.", "EAN-Code", "Hersteller", "ME", "Gültig ab", "Notiz"];
        var found = FirstMapping.Of([.. names.Select(name => new FoundColumn(name, 1, [new FoundSample("1")]))], target.Fields, target.Words).ToDictionary(field => field.FieldId, field => field.Column);
        Assert.Equal(new Dictionary<string, string?>
        {
            ["sku"] = "Artikel-Nr.", ["name"] = "Bezeichnung", ["price_net"] = "Händlerpreis netto", ["price_list"] = "UVP inkl. MwSt.", ["gtin"] = "EAN-Code", ["brand"] = "Hersteller", ["unit"] = "ME", ["valid_from"] = "Gültig ab",
        }, found);
    }

    /// <summary>The engine reads typed text the German way. Whoever writes numbers the English way must not get a thousand times the price.</summary>
    [Theory]
    [InlineData("en", "1.125", "1,125")]
    [InlineData("en", "1,125.50", "1125,50")]
    [InlineData("de", "1,125", "1,125")]
    [InlineData("de", "1.125", "1125")]
    public void A_typed_number_counts_in_the_language_of_the_person(string language, string typed, string german)
    {
        var expected = decimal.Parse(german, System.Globalization.CultureInfo.GetCultureInfo("de-DE"));
        foreach (Step step in new Step[] { new WhenEmpty(typed), new FixedValue(typed) })
        {
            var stored = TypedValue.Store(step, FieldType.Number, language);
            var text = stored is WhenEmpty when ? when.Text : ((FixedValue)stored).Text;
            Assert.True(NumberReader.ReadTyped(text) is { } read && Equals(read, NumberReader.ReadTyped(expected.ToString("0.#########", System.Globalization.CultureInfo.GetCultureInfo("de-DE")))), text);
        }
    }

    [Fact]
    public void A_typed_number_is_shown_the_way_it_was_typed()
    {
        var stored = TypedValue.Store(new WhenEmpty("1,125.5"), FieldType.Money, "en");
        Assert.Equal("1125.5", ((WhenEmpty)TypedValue.Show(stored, FieldType.Money, "en")).Text);
        Assert.Equal("1125,5", ((WhenEmpty)TypedValue.Show(stored, FieldType.Money, "de")).Text);
        Assert.Equal(new WhenEmpty("1,125.5"), TypedValue.Store(new WhenEmpty("1,125.5"), FieldType.Text, "en")); // a text stays a text
        Assert.Equal(new WhenEmpty("on request"), TypedValue.Store(new WhenEmpty("on request"), FieldType.Money, "en"));

        // a step that runs for many fields: a number means the same for everybody, and all the rest stays as it was typed
        foreach (var (typed, number) in new[] { ("1.125", 1.125m), ("1,125", 1125m), ("12.5", 12.5m) })
        {
            var shared = (WhenEmpty)TypedValue.Store(new WhenEmpty(typed), null, "en");
            Assert.Equal(number, NumberReader.ReadTyped(shared.Text)!.Value.Number);
            Assert.Equal(number, NumberReader.ReadTyped(((WhenEmpty)TypedValue.Show(shared, null, "en")).Text, NumberStyle.English)!.Value.Number);
            Assert.Equal(shared, TypedValue.Show(shared, null, "de"));
        }

        Assert.Equal(new WhenEmpty("on request"), TypedValue.Store(new WhenEmpty("on request"), null, "en"));
        Assert.All((FieldType?[])[null, FieldType.Money], type => Assert.Equal(new WhenEmpty(""), TypedValue.Show(TypedValue.Store(new WhenEmpty(""), type, "en"), type, "en"))); // proposed, and not filled in yet
        Assert.Equal(new WhenEmpty("1.125"), TypedValue.Store(new WhenEmpty("1.125"), null, "de"));
    }
}
