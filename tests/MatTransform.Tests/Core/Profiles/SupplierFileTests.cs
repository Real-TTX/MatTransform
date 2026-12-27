using MatTransform.Core.Profiles;

namespace MatTransform.Tests.Core.Profiles;

/// <summary>By what the next file of a supplier is recognised.</summary>
public sealed class SupplierFileTests
{
    [Theory]
    [InlineData("tannhof_preise_2027-02.xlsx", "tannhofpreise")]
    [InlineData("Tannhof Preise 2027-03 (2).XLSX", "tannhofpreise")]
    [InlineData("Größenliste.csv", "größenliste")]
    [InlineData("2027.csv", null)]
    public void The_stem_has_only_letters(string name, string? stem) => Assert.Equal(stem, SupplierFile.StemOf(name));

    [Fact]
    public void Columns_are_counted_that_are_there() => Assert.Equal((2, 3), SupplierFile.Match(["sku", "name", "price"], new HashSet<string> { "name", "sku", "colour" }));
}
