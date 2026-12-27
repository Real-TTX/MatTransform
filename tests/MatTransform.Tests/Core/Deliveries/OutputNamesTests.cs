using MatTransform.Core.Deliveries;
using MatTransform.Engine.Writing;

namespace MatTransform.Tests.Core.Deliveries;

/// <summary>What the files of one delivery are called. Two with the same name would replace each other wherever they are kept.</summary>
public sealed class OutputNamesTests
{
    private static readonly DateTime Now = new(2027, 2, 1, 8, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Only_where_two_are_the_same_the_name_of_the_output_goes_in() => Assert.Equal(
        ["Falkner Webshop.csv", "Falkner Marktplatz.csv", "Falkner.json"], NamesOf(Csv("Webshop"), Csv("Marktplatz"), new RunOutput("c", "Kasse", new Output("Kasse", new JsonFormat()) { FileName = "{lieferant}" })));

    [Fact]
    public void Three_outputs_that_differ_only_in_signs_a_file_cannot_have_get_numbers() =>
        Assert.Equal(["Falkner a_b.csv", "Falkner a_b (2).csv", "Falkner a_b (3).csv"], NamesOf(Csv("a/b"), Csv("a:b"), Csv("A?B")).Select(name => name.Replace("A_B", "a_b", StringComparison.Ordinal)));

    private static IEnumerable<string> NamesOf(params RunOutput[] outputs) => OutputNames.Of(outputs, "liste.csv", "Falkner", Now).Values;

    private static RunOutput Csv(string name) => new(name, name, new Output(name, new CsvFormat()) { FileName = "{lieferant}" });
}
