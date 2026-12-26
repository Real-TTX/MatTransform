using System.Text;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Tests;

public sealed class JsonAndXmlTests
{
    [Fact]
    public void Finds_the_list_deep_inside()
    {
        var table = Make.Json("""{ "tags": ["a", "b"], "data": { "import": { "items": [ { "Nr": "A1", "Preis": 12.50, "aktiv": true, "x": null }, { "Nr": "A2", "Neu": "ja" } ] } } }""");
        Assert.Equal("data/import/items", table.List);
        Assert.Equal(["tags", "data/import/items"], table.Lists.Select(list => list.Id));
        Assert.Equal(["Nr", "Preis", "aktiv", "x", "Neu"], table.Names());
        Assert.Equal(["A1|12.5|true||", "A2||||ja"], table.Lines());
    }

    [Fact]
    public void Nested_values_stay_as_text() =>
        Assert.Equal(["""A1|{"net":1}|[1,2]"""], Make.Json("""[ { "Nr": "A1", "Preis": {"net":1}, "Liste": [1,2] } ]""").Lines());

    [Theory]
    [InlineData("""[ "a", "b" ]""", new[] { "Value" }, new[] { "a", "b" })]
    [InlineData("""{ "Nr": "A1", "Text": "x" }""", new[] { "Nr", "Text" }, new[] { "A1|x" })]
    [InlineData("""[ ["Nr", "Text"], ["A1", "x"] ]""", new[] { "Nr", "Text" }, new[] { "A1|x" })]
    [InlineData("""[ { "a": 1, }, /* comment */ { "a": 2 } ]""", new[] { "a" }, new[] { "1", "2" })]
    public void Other_shapes_of_json(string json, string[] names, string[] lines)
    {
        var table = Make.Json(json);
        Assert.Equal(names, table.Names());
        Assert.Equal(lines, table.Lines());
    }

    [Fact]
    public void A_chosen_list_works_for_one_entry_and_for_none()
    {
        var options = new ReadOptions { List = "shop/items" };
        Assert.Equal(["1", "2"], Make.Json("""{ "shop": { "items": [ { "a": 1 }, { "a": 2 } ] } }""", options).Lines());
        Assert.Equal(["1"], Make.Json("""{ "shop": { "items": { "a": 1 } } }""", options).Lines());
        Assert.Equal(["1", "2"], Make.Json("""{ "shop": [ { "items": [ { "a": 1 } ] }, { "items": [ { "a": 2 } ] } ] }""", options).Lines());
        Assert.Equal(ReadProblem.Empty, Assert.Throws<ReadException>(() => Make.Json("""{ "shop": { "items": [] } }""", options)).Problem);
        Assert.Equal(ReadProblem.ListMissing, Assert.Throws<ReadException>(() => Make.Json("""{ "shop": {} }""", options)).Problem);
    }

    [Fact]
    public void Broken_json_names_the_line()
    {
        var error = Assert.Throws<ReadException>(() => Make.Json("[\n{ \"a\": 1 },\n{ \"a\": }\n]"));
        Assert.Equal(ReadProblem.Damaged, error.Problem);
        Assert.Equal("line 3", error.Detail);
    }

    [Fact]
    public void Finds_the_element_that_repeats()
    {
        var table = Make.Xml("""
            <?xml version="1.0"?>
            <catalog version="2"><head><date>2027-01-01</date></head>
              <items>
                <item id="1"><name>Ordner &amp; Co</name><price currency="EUR">12.50</price><image>a.jpg</image><image>b.jpg</image></item>
                <item id="2"><name><![CDATA[Locher <groß>]]></name><size><w>10</w><h>20</h></size></item>
              </items>
            </catalog>
            """);
        Assert.Equal("catalog/items/item", table.List);
        Assert.Equal(["@id", "name", "price", "price@currency", "image", "image_2", "size"], table.Names());
        Assert.Equal(["1|Ordner & Co|12.50|EUR|a.jpg|b.jpg|", "2|Locher <groß>|||||<w>10</w><h>20</h>"], table.Lines());
        Assert.Equal(NumberStyle.English, table.Columns[2].Style.Numbers);
    }

    [Fact]
    public void A_chosen_element_works_when_it_occurs_only_once()
    {
        const string xml = "<catalog><items><item><nr>1</nr><image>a</image><image>b</image></item></items></catalog>";
        Assert.Equal(["1|a|b"], Make.Xml(xml, new ReadOptions { List = "catalog/items/item" }).Lines());
        Assert.Equal(ReadProblem.ListMissing, Assert.Throws<ReadException>(() => Make.Xml(xml, new ReadOptions { List = "catalog/products" })).Problem);
    }

    [Fact]
    public void A_single_entry_is_one_row() => Assert.Equal(["1|x"], Make.Xml("<articles><article><nr>1</nr><text>x</text></article></articles>").Lines());

    [Fact]
    public void Repeated_words_are_a_list_too() => Assert.Equal(["a", "b"], Make.Xml("<names><name>a</name><name>b</name></names>").Lines());

    [Fact]
    public void Namespaces_do_not_get_in_the_way() =>
        Assert.Equal(["1|2"], Make.Xml("""<f:feed xmlns:f="urn:f" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"><f:e><f:a>1</f:a><b xsi:nil="false">2</b></f:e></f:feed>""", new ReadOptions { List = "feed/e" }).Lines());

    [Fact]
    public void Xml_in_the_Windows_encoding_that_does_not_say_so()
    {
        const string xml = "<list><e><a>Tür</a></e><e><a>5 €</a></e></list>";
        Assert.Equal(["Tür", "5 €"], Make.File(Make.Windows1252.GetBytes(xml), "list.xml").Lines());
        Assert.Equal(["Tür", "5 €"], Make.File(Make.Windows1252.GetBytes("<?xml version=\"1.0\" encoding=\"UTF-8\"?>" + xml), "list.xml").Lines());
        Assert.Equal(["Tür", "5 €"], Make.File(Make.Windows1252.GetBytes("<?xml version=\"1.0\" encoding=\"windows-1252\"?>" + xml), "list.xml").Lines());
    }

    [Fact]
    public void Foreign_files_and_entities_are_never_followed()
    {
        const string xml = """<!DOCTYPE l [<!ENTITY x SYSTEM "file:///etc/passwd">]><l><e>&x;</e><e>b</e></l>""";
        Assert.Equal(ReadProblem.Damaged, Make.Fails(Encoding.UTF8.GetBytes(xml), "list.xml"));
    }

    [Fact]
    public void Half_an_emoji_does_not_spoil_the_list()
    {
        using var table = Make.Json("""[{"nr":"A1","t":"Super \ud83d","\ud83dx":"1\n\u00fc\"\\"},{"nr":"A2","t":"\ud83d\ude00"}]""");
        Assert.Equal(["nr", "t", "\uFFFDx"], table.Names());
        Assert.Equal(["A1|Super \uFFFD|1\nü\"\\", "A2|😀|"], table.Lines());
    }

    [Fact]
    public void The_same_name_twice_keeps_both_values()
    {
        using var table = Make.Json("""[{"nr":"A1","price":10,"price":12},{"nr":"A2","price":2}]""");
        Assert.Equal(["nr", "price", "price_2"], table.Names());
        Assert.Equal(["A1|10|12", "A2|2|"], table.Lines());
    }

    [Theory]
    [InlineData("""{"products":[{"sku":"P1","price":20,"variants":[{"sku":"P1-S","price":18},{"sku":"P1-L","price":22}]}]}""", "products")]
    [InlineData("""{"products":[{"sku":"P1","price":20,"tiers":[{"from":1,"price":18},{"from":5,"price":17},{"from":9,"price":16}]},{"sku":"P2","price":20,"tiers":[{"from":1,"price":18}]}]}""", "products")]
    [InlineData("""{"categories":[{"name":"A","items":[{"sku":"1","price":2},{"sku":"2","price":3}]},{"name":"B","items":[{"sku":"3","price":4}]}]}""", "categories/items")]
    [InlineData("""{"units":[{"id":1,"name":"Stk"},{"id":2,"name":"Pack"}],"items":[{"sku":"1","price":2,"text":"a"},{"sku":"2","price":3,"text":"b"},{"sku":"3","price":3,"text":"c"}]}""", "items")]
    public void The_articles_are_the_list_and_not_their_tiers(string json, string expected) => Assert.Equal(expected, Make.Json(json).List);

    [Theory]
    [InlineData("<articles><article><nr>1</nr><price>5</price><tier><nr>10</nr><price>4</price></tier><tier><nr>20</nr><price>3</price></tier></article></articles>", "articles/article")]
    [InlineData("""<shop><category name="A"><item><nr>1</nr><price>2</price></item><item><nr>2</nr><price>2</price></item></category><category name="B"><item><nr>3</nr><price>2</price></item></category></shop>""", "shop/category/item")]
    [InlineData("""<rss xmlns:atom="urn:atom"><channel><title>Shop</title><link>https://example.com</link><atom:link href="https://example.com/feed" rel="self"/><item><id>1</id></item><item><id>2</id></item></channel></rss>""", "rss/channel/item")]
    public void The_articles_are_the_element_and_not_their_tiers(string xml, string expected) => Assert.Equal(expected, Make.Xml(xml).List);

    [Fact]
    public void Thousands_of_articles_in_one_category_are_no_columns()
    {
        var items = string.Concat(Enumerable.Range(1, 20_000).Select(i => $"<item><nr>{i}</nr></item>"));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        using var table = Make.Xml($"""<shop><category name="A">{items}</category><category name="B"><item><nr>x</nr></item></category></shop>""");
        Assert.Equal(("shop/category/item", 20_001), (table.List, table.RowCount));

        // the categories as rows are too wide, and that is not the fault of the file
        Assert.Equal(ReadProblem.TooWide, Assert.Throws<ReadException>(() => Make.Xml($"<shop><category>{items}</category></shop>", new ReadOptions { List = "shop/category" })).Problem);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), watch.Elapsed.ToString());
    }

    [Fact]
    public void Net_and_gross_do_not_share_a_column()
    {
        using var kinds = Make.Xml("""<l><a><nr>1</nr><price type="net">10.00</price><price type="gross">11.90</price></a><a><nr>2</nr><price type="gross">23.80</price></a></l>""");
        Assert.Equal(["nr", "price (net)", "price (gross)"], kinds.Names());
        Assert.Equal(["1|10.00|11.90", "2||23.80"], kinds.Lines());

        using var spaces = Make.Xml("""<l xmlns:n="urn:n" xmlns:g="urn:g"><a><n:price>10.00</n:price><g:price>11.90</g:price></a><a><g:price>23.80</g:price></a></l>""");
        Assert.Equal(["n:price", "g:price"], spaces.Names());
        Assert.Equal(["10.00|11.90", "|23.80"], spaces.Lines());

        // which picture it is says nothing about the picture
        using var pictures = Make.Xml("""<l><a><img id="1">a</img><img id="2">b</img></a><a><img id="3">c</img><img id="4">d</img></a></l>""");
        Assert.Equal(["img", "img@id", "img_2", "img_2@id"], pictures.Names());
    }

    [Theory]
    [InlineData("ISO-8859-1", "windows")]
    [InlineData("us-ascii", "windows")]
    [InlineData("ANSI", "windows")]
    [InlineData("ISO-8859-1", "mark")]
    [InlineData("ISO-8859-1", "utf-8")]
    [InlineData("windows-1252", "mark")]
    [InlineData("utf-16", "utf-8")]
    [InlineData("utf8", "utf-8")]
    [InlineData("utf8", "windows")]
    public void The_first_line_of_xml_may_be_wrong(string declared, string real)
    {
        var xml = $"<?xml version=\"1.0\" encoding=\"{declared}\"?><l><a><t>Tür „5 €“</t></a><a><t>x</t></a></l>";
        byte[] bytes = real == "windows" ? Make.Windows1252.GetBytes(xml) : [.. real == "mark" ? Encoding.UTF8.GetPreamble() : [], .. Encoding.UTF8.GetBytes(xml)];
        Assert.Equal(["Tür „5 €“", "x"], Make.File(bytes, "list.xml").Lines());
    }

    [Fact]
    public void Another_encoding_that_xml_names_is_used()
    {
        _ = Make.Windows1252;
        var bytes = Encoding.GetEncoding("iso-8859-2").GetBytes("<?xml version=\"1.0\" encoding=\"iso-8859-2\"?><l><a><t>Łódź</t></a><a><t>x</t></a></l>");
        Assert.Equal(["Łódź", "x"], Make.File(bytes, "list.xml").Lines());
    }

    [Fact]
    public void The_blank_between_two_tags_belongs_to_the_text()
    {
        Assert.Equal("Farbe <b>rot</b> <i>matt</i>", Make.Xml("<l><a><t>Farbe <b>rot</b> <i>matt</i></t></a><a><t>x</t></a></l>").Rows().First().Cells[0].AsText());
        Assert.Equal("<w>10</w><h>20</h>", Make.Xml("<l><a><t>\n  <w>10</w>\n  <h>20</h>\n</t></a><a><t>x</t></a></l>").Rows().First().Cells[0].AsText());
    }

    [Fact]
    public void Broken_xml_names_the_line()
    {
        var error = Assert.Throws<ReadException>(() => Make.Xml("<list>\n<e>1</e>\n<e>2</f>\n</list>"));
        Assert.Equal(ReadProblem.Damaged, error.Problem);
        Assert.Equal("line 3", error.Detail);
    }
}
