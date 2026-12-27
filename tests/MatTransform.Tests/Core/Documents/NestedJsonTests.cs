using MatTransform.Core.Documents;

namespace MatTransform.Tests.Core.Documents;

public sealed class NestedJsonTests
{
    [Theory]
    [InlineData("""{"net":39.5,"currency":"EUR"}""", "net 39.5 · currency EUR")]
    [InlineData("""{"price":{"net":1},"tags":["a","b"],"old":null,"new":true}""", "net 1 · tags a · b · new true")]
    [InlineData("""[{"from":10,"price":1.5},{"from":50,"pri""", "from 10 · price 1.5 · from 50 …")]
    [InlineData("[]", "[]")]
    [InlineData("{} oder nichts", "{} oder nichts")]
    [InlineData("[neu] Rohr", "[neu] Rohr")]
    [InlineData("Rohr", "Rohr")]
    [InlineData("", "")]
    public void A_value_with_values_inside_can_be_read_by_people(string text, string line) => Assert.Equal(line, NestedJson.Line(text));
}
