using MatTransform.Engine.Values;

namespace MatTransform.Engine.Tests;

public sealed class PriceUnitTests
{
    [Theory]
    [InlineData("12,50 €", "eur")]
    [InlineData("EUR 12,50", "eur")]
    [InlineData("$12.50", "usd")]
    [InlineData("12,50 €/100 Stk", "eur/100stk")]
    [InlineData("12,50 $ netto", "usd")]
    [InlineData("12,50", "")]
    [InlineData("auf Anfrage", "")]
    public void The_unit_beside_a_price_is_found(string cell, string expected) => Assert.Equal(expected, PriceUnit.Of(Value.Of(cell)));

    [Fact]
    public void A_number_has_no_unit() => Assert.Equal("", PriceUnit.Of(Value.Of(12.5m)));

    [Theory]
    [InlineData("eur", "eur", true)]
    [InlineData("eur", "", true)]
    [InlineData("eur", "usd", false)]
    [InlineData("eur", "eur/100stk", false)]
    [InlineData("", "eur/100stk", false)]
    public void A_currency_that_only_one_names_is_no_contradiction(string one, string other, bool fits) => Assert.Equal((fits, fits), (PriceUnit.Fits(one, other), PriceUnit.Fits(other, one)));
}
