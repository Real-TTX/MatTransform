using MatTransform.Core.Documents;

namespace MatTransform.Tests.Core.Documents;

/// <summary>Cells that other people have written and a spreadsheet opens.</summary>
public sealed class SpreadsheetCellTests
{
    [Theory]
    [InlineData("=1+1", "'=1+1")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData("-cmd|x", "'-cmd|x")]
    [InlineData("+A1", "'+A1")]
    [InlineData("\t=1", "'\t=1")]
    [InlineData("-12,50", "-12,50")]
    [InlineData("+49 30 1234", "+49 30 1234")]
    [InlineData("4006381333931", "4006381333931")]
    [InlineData("", "")]
    [InlineData("a;b", "\"a;b\"")]
    [InlineData("a,b", "a,b")]
    [InlineData("3\" Rohr", "\"3\"\" Rohr\"")]
    [InlineData("a\nb", "\"a\nb\"")]
    [InlineData("=A1;B1", "\"'=A1;B1\"")]
    public void A_formula_is_guarded_and_a_number_stays_one(string text, string cell) => Assert.Equal(cell, SpreadsheetCell.Write(text, ';'));

    [Fact]
    public void The_separator_is_the_one_of_the_language() => Assert.Equal((';', ','), (SpreadsheetCell.SeparatorOf("de"), SpreadsheetCell.SeparatorOf("en")));
}
