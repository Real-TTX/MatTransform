using MatTransform.Engine.Mapping;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Tests;

/// <summary>Objects, lists and elements inside of an article.</summary>
public sealed class ValuesInsideTests
{
    [Fact]
    public void An_object_and_a_list_give_their_values_columns_of_their_own()
    {
        using var table = Make.Json("""
            [ { "nr": "A1", "title": { "de": "Rohr", "en": "Pipe" }, "pricing": { "net": 5.5, "tax": { "rate": 19 } }, "images": ["a.jpg", "b.jpg"], "tiers": [ { "from": 1, "price": 5 }, { "from": 10, "price": 4 } ] },
              { "nr": "A2", "title": null, "pricing": { "net": 7 }, "images": [], "tiers": [ { "from": 1, "price": 6 } ] },
              { "nr": "A3", "title": "Bogen", "images": "c.jpg" } ]
            """);
        Assert.Equal(
            ["nr", "title / de", "title / en", "pricing / net", "pricing / tax / rate", "images", "images_2", "tiers / from", "tiers / price", "tiers_2 / from", "tiers_2 / price", "title"],
            table.Names());
        Assert.Equal(["A1|Rohr|Pipe|5.5|19|a.jpg|b.jpg|1|5|10|4|", "A2|||7||||1|6|||", "A3|||||c.jpg||||||Bogen"], table.Lines());
    }

    [Fact]
    public void So_do_the_elements_inside_of_an_element()
    {
        using var table = Make.Xml("""
            <l><a><nr>1</nr><size><w unit="mm">10</w><h>20</h></size><prices><price type="net">5</price><price type="gross">6</price></prices><tier><qty>1</qty></tier><tier><qty>10</qty></tier></a>
               <a><nr>2</nr><size/><prices><price type="gross">8</price></prices></a></l>
            """);
        Assert.Equal(["nr", "size / w", "size / w@unit", "size / h", "prices / price (net)", "prices / price (gross)", "tier / qty", "tier_2 / qty"], table.Names());
        Assert.Equal(["1|10|mm|20|5|6|1|10", "2|||||8||"], table.Lines());
    }

    [Theory]
    [InlineData("<t>Farbe <b>rot</b></t>", "Farbe <b>rot</b>")]
    [InlineData("<t><p>Farbe</p><p>rot</p></t>", "<p>Farbe</p><p>rot</p>")]
    [InlineData("<t><b>rot</b> <i>matt</i></t>", "<b>rot</b> <i>matt</i>")]
    public void A_formatted_text_is_one_value(string element, string expected)
    {
        using var table = Make.Xml($"<l><a>{element}</a><a><t>x</t></a></l>");
        Assert.Equal(["t"], table.Names());
        Assert.Equal([expected, "x"], table.Lines());
        Assert.Empty(Make.Run(table).Codes());
    }

    /// <summary>Nobody finds a price among the numbers of a hundred warehouses, and a cell for each of them would make a small file a big one.</summary>
    [Fact]
    public void Too_many_values_stay_whole_and_no_field_takes_them()
    {
        var devices = string.Join(',', Enumerable.Range(1, 60).Select(i => $"\"X{i}\""));
        using var json = Make.Json($$"""[ { "nr": "A1", "data": { "name": "Toner", "fits": [{{devices}}] } } ]""");
        Assert.Equal(["nr", "data / name", "data / fits"], json.Names());
        var finding = Assert.Single(Make.Run(json).Check().Findings);
        Assert.Equal((ProblemCode.ValuesInside, "data / fits", true), (finding.Code, finding.FieldId, finding.Blocks));

        using var xml = Make.Xml($"<l><a><nr>1</nr><fits>{string.Concat(Enumerable.Range(1, 260).Select(i => $"<x>{i}</x>"))}</fits></a><a><nr>2</nr></a></l>");
        Assert.Equal(["nr", "fits"], xml.Names());
        Assert.Equal([ProblemCode.ValuesInside], Make.Run(xml).Codes());
        Assert.Equal(ProblemCode.ValuesInside, Make.One(Make.Field("f", FieldType.Money), Make.Json($$"""[ { "v": [{{devices}}] } ]""")).Problem?.Code);
    }

    [Theory]
    [InlineData("nr;variants / ean;variants_2 / ean", "EAN", "EAN*", "")]
    [InlineData("nr;detail / ean", "EAN", "EAN*", "EAN=detail / ean")]
    public void The_first_of_several_variants_is_not_the_article(string columns, string field, string word, string expected)
    {
        var found = MappingSuggester.Suggest(columns.Split(';'), [Make.Field(field)], [new WordEntry(word, field)]);
        Assert.Equal(expected, string.Join(';', found.Select(one => $"{one.FieldId}={one.Column}")));
    }
}
