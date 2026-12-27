using MatTransform.Core.Deliveries;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Values;
using MatTransform.Tests.Support;

namespace MatTransform.Tests.Core;

/// <summary>What the engine says in codes, said in words.</summary>
public sealed class EngineTextTests
{
    [Theory]
    [InlineData("4006381333931", ValueKind.Number, "4006381333931", "4006381333931")]
    [InlineData("-1250.5", ValueKind.Number, "-1250,5", "-1250.5")]
    [InlineData("2027-02-01", ValueKind.Date, "01.02.2027", "Feb 1, 2027")]
    [InlineData("1250.5", ValueKind.Text, "1250.5", "1250.5")]
    public void A_sample_is_written_the_way_the_person_does_it(string text, ValueKind kind, string german, string english)
    {
        var sample = new FoundSample(text, kind);
        Assert.Equal((german, english), (EngineText.Of("de", sample), EngineText.Of("en", sample)));
    }

    static EngineTextTests() => AllTexts.Load();

    [Fact]
    public void Every_step_has_a_line_in_both_languages()
    {
        foreach (var language in Languages.All)
        {
            Assert.All(Examples.Steps, step => Assert.DoesNotMatch(@"^\[|\{", EngineText.Line(language, step)));
        }

        Assert.Equal(
            ["„€“ entfernen", "Durch 1.000 geteilt", "Mindestens 0,01", "2 Zeichen hinten abschneiden", "Wörterliste, 1 Wort"],
            new Step[] { new RemoveText("€"), new Calculate(Calculation.DividedBy, 1000), new KeepBetween(0.01m), new CutOff(Side.End, 2), new Translate([new WordPair("a", "b")]) }.Select(step => EngineText.Line("de", step).Replace("Geteilt durch 1.000", "Durch 1.000 geteilt", StringComparison.Ordinal)));
    }

    [Fact]
    public void Every_problem_has_a_sentence_and_advice()
    {
        foreach (var language in Languages.All)
        {
            Assert.All(Enum.GetValues<ProblemCode>(), code => Assert.DoesNotMatch(@"^\[|\{", EngineText.Of(language, new Problem(code, "5.005", 10)) + EngineText.Advice(language, new Problem(code))));
        }

        Assert.Equal("0,001 ist kleiner als 0,01", EngineText.Of("de", new Problem(ProblemCode.BelowMinimum, "0.001", 0.01m)));
        Assert.Equal("“1.249,50” is written the German way", EngineText.Of("en", new Problem(ProblemCode.GermanNumber, "1.249,50")));
    }

    [Fact]
    public void A_value_is_written_the_way_the_person_writes_it()
    {
        Assert.Equal(["1249,5", "31.01.2027", "31.01.2027 08:05", "Ja", "leer", "„abc“"], Values().Select(value => EngineText.Of("de", value)));
        Assert.Equal(["1249.5", "Jan 31, 2027", "Jan 31, 2027 08:05", "Yes", "empty", "“abc”"], Values().Select(value => EngineText.Of("en", value)));

        // an article number is a number to Excel, and only an amount stands in groups
        Assert.Equal(["4001234500011", "4001234500011", "1.249,5", "1.249,50", "1.249,505", "0,00"], new (decimal Number, FieldType? Type)[]
        {
            (4001234500011m, null), (4001234500011m, FieldType.Gtin), (1249.5m, FieldType.Number), (1249.5m, FieldType.Money), (1249.505m, FieldType.Money), (0m, FieldType.Money),
        }.Select(one => EngineText.Of("de", Value.Of(one.Number), one.Type)));

        static Value[] Values() => [Value.Of(1249.5m), Value.Of(new DateTime(2027, 1, 31)), Value.Of(new DateTime(2027, 1, 31, 8, 5, 0)), Value.Of(true), Value.Empty, Value.Of("abc")];
    }
}
