using MatTransform.Core.Documents;
using MatTransform.Engine.Mapping;

namespace MatTransform.Tests.Core.Documents;

/// <summary>What the list of one supplier has taught is proposed to the next one, and pulls no wrong column there.</summary>
public sealed class LearnedWordTests
{
    private static readonly TargetField[] Fields = [new("net", "Einkaufspreis", "net", FieldType.Money), new("rrp", "UVP", "rrp", FieldType.Money)];

    private static readonly WordList Typed = new([.. WordList.New.Rows, new WordRow("typed", new WordEntry("EK*", "net"))]);

    [Theory]
    [InlineData("UVP", "UVP|Einkaufspreis", "net=Einkaufspreis rrp=UVP")] // the name of another field
    [InlineData("Preis", "Preis|Einkaufspreis", "net=Einkaufspreis")] // the right one is there too
    [InlineData("Preis", "Preis|EK netto", "net=EK netto")] // somebody has typed that word
    [InlineData("Netto", "Netto|UVP", "net=Netto rrp=UVP")] // what it was learned for
    public void It_only_fills_what_nothing_else_does(string learned, string columns, string expected)
    {
        var words = Typed.Learn(learned, "net", "Falkner")!;
        var found = MappingSuggester.Suggest(columns.Split('|'), Fields, [.. words.Rows.Select(row => row.Entry)]);
        Assert.Equal(expected, string.Join(' ', found.Select(one => $"{one.FieldId}={one.Column}")));
    }
}
