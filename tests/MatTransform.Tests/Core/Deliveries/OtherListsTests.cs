using System.Text;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;

namespace MatTransform.Tests.Core.Deliveries;

/// <summary>What stands in a file beside the list that is read.</summary>
public sealed class OtherListsTests
{
    [Fact]
    public void The_list_that_is_left_out_is_named()
    {
        var others = OtherLists.Of(Open("""{"articles":[{"sku":"A1","price":1.5},{"sku":"A2","price":2.5}],"accessories":[{"sku":"Z1","price":0.5},{"sku":"Z2","price":0.7}]}"""))!;
        Assert.Equal(["accessories"], others.Left);
        Assert.Contains("articles", others.Read, StringComparison.Ordinal);
    }

    [Fact]
    public void The_prices_inside_of_an_article_are_no_list_of_their_own() => Assert.Null(
        OtherLists.Of(Open("""{"articles":[{"sku":"A1","prices":[{"from":1,"price":1.5},{"from":10,"price":1.2}]},{"sku":"A2","prices":[{"from":1,"price":2.5},{"from":10,"price":2.2}]}]}""")));

    [Theory]
    [InlineData(false, new[] { "articles", "accessories" }, false)] // nobody has decided
    [InlineData(true, new[] { "articles", "accessories" }, true)]
    [InlineData(true, new[] { "articles" }, false)] // the other one is new
    public void They_are_known_when_somebody_has_chosen_with_all_of_them_there(bool isChosen, string[] known, bool expected)
    {
        var table = Open("""{"articles":[{"sku":"A1","price":1.5},{"sku":"A2","price":2.5}],"accessories":[{"sku":"Z1","price":0.5},{"sku":"Z2","price":0.7}]}""");
        var content = new ProfileContent(new Profile { Reading = new ReadOptions { List = isChosen ? table.List : null } }, "", []) { KnownLists = known };
        Assert.Equal(expected, OtherLists.Of(table, content)!.IsKnown);
    }

    private static SourceTable Open(string json) => SourceTable.Open(new MemoryStream(Encoding.UTF8.GetBytes(json)), "liste.json", null);
}
