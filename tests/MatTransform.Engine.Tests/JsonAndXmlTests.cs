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
    public void A_missing_list_names_the_ones_there_are()
    {
        var chosen = new ReadOptions { List = "shop/items" };
        var json = Assert.Throws<ReadException>(() => Make.Json("""{ "articles": [ { "sku": "A1" }, { "sku": "A2" } ], "stores": [ { "id": 1 } ] }""", chosen));
        Assert.Equal([("articles", 2), ("stores", 1)], json.Lists.Select(list => (list.Id, list.Rows)));
        var xml = Assert.Throws<ReadException>(() => Make.Xml("<shop><article><nr>1</nr></article><article><nr>2</nr></article></shop>", chosen));
        Assert.Equal([("shop/article", 2)], xml.Lists.Select(list => (list.Id, list.Rows)));
        Assert.Empty(Assert.Throws<ReadException>(() => Make.Json("[")).Lists);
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
    public void A_name_that_only_an_empty_row_has_is_a_column_too()
    {
        using var table = Make.Json("""[{"nr":"A1"},{"text":null}]""");
        Assert.Equal(["nr", "text"], table.Names());
        Assert.Equal(["A1|"], table.Lines());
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
    [InlineData("""{"products":[{"sku":"A1","price":20,"prices":[{"sku":"A1","from":1,"price":18,"currency":"EUR"},{"sku":"A1","from":10,"price":17,"currency":"EUR"}]},{"sku":"A2","price":30,"prices":[{"sku":"A2","from":1,"price":28,"currency":"EUR"}]}]}""", "products")]
    [InlineData("""{"products":[{"sku":"A1","price":5,"images":[{"url":"a.jpg","alt":"x","sort":1},{"url":"b.jpg","alt":"y","sort":2}]},{"sku":"A2","price":6,"images":[{"url":"c.jpg","alt":"z","sort":1}]}]}""", "products")]
    [InlineData("""{"products":[{"sku":"A1","price":{"net":5,"gross":6},"attributes":[{"name":"Farbe","value":"rot"},{"name":"Mass","value":"10"}]},{"sku":"A2","price":{"net":7,"gross":8},"attributes":[{"name":"Farbe","value":"blau"}]}]}""", "products")]
    [InlineData("""{"products":[{"sku":"A1","name":"Hemd","tiers":[{"from":1,"to":9,"price":5},{"from":10,"to":99,"price":4}]},{"sku":"A2","name":"Hose","tiers":[{"from":1,"to":9,"price":6}]}]}""", "products")]
    [InlineData("""{"products":[{"id":1,"title":"Hemd","variants":[{"sku":"H-S","price":5},{"sku":"H-L","price":6}],"images":[{"id":7,"src":"a","width":1,"height":2,"alt":"b"}]}]}""", "products/variants")]
    [InlineData("""{"categories":[{"id":1,"name":"Pumpen","text":"Alle","image":"a.jpg","items":[{"sku":"P1","price":1},{"sku":"P2","price":2},{"sku":"P3","price":3}]},{"id":2,"name":"Rohre","text":"Alle","image":"b.jpg","items":[{"sku":"R1","price":1}]}]}""", "categories/items")]
    [InlineData("""{"groups":[{"nr":"G1","name":"Pumpen","seo":{"title":"x","text":"y"},"items":[{"nr":"1","price":1},{"nr":"2","price":2}]},{"nr":"G2","name":"Rohre","seo":{"title":"x","text":"y"},"items":[{"nr":"3","price":1}]}]}""", "groups/items")]
    [InlineData("""{"products":[{"id":"A1","name":"Pumpe","price":5}],"categories":[{"id":1,"name":"a"},{"id":2,"name":"b"},{"id":3,"name":"c"},{"id":4,"name":"d"}]}""", "products")]
    [InlineData("""{"data":{"products":{"edges":[{"node":{"sku":"A1","price":5}},{"node":{"sku":"A2","price":6}}]}}}""", "data/products/edges/node")]
    public void The_articles_are_the_list_and_not_their_tiers(string json, string expected) => Assert.Equal(expected, Make.Json(json).List);

    [Theory]
    [InlineData("<articles><article><nr>1</nr><price>5</price><tier><nr>10</nr><price>4</price></tier><tier><nr>20</nr><price>3</price></tier></article></articles>", "articles/article")]
    [InlineData("""<shop><category name="A"><item><nr>1</nr><price>2</price></item><item><nr>2</nr><price>2</price></item></category><category name="B"><item><nr>3</nr><price>2</price></item></category></shop>""", "shop/category/item")]
    [InlineData("""<rss xmlns:atom="urn:atom"><channel><title>Shop</title><link>https://example.com</link><atom:link href="https://example.com/feed" rel="self"/><item><id>1</id></item><item><id>2</id></item></channel></rss>""", "rss/channel/item")]
    [InlineData("""<shop><category id="1" name="A" url="a" sort="1"><item nr="1" price="5"/><item nr="2" price="6"/></category><category id="2" name="B" url="b" sort="2"><item nr="3" price="5"/></category></shop>""", "shop/category/item")]
    [InlineData("<l><a><nr>1</nr><price>5</price><tier><nr>10</nr><price>4</price><cur>EUR</cur></tier><tier><nr>20</nr><price>3</price><cur>EUR</cur></tier></a><a><nr>2</nr><price>6</price></a></l>", "l/a")]
    [InlineData("<feed><entry><id>1</id><price>5.00 EUR</price><shipping><country>DE</country><service>Std</service><price>4.95 EUR</price></shipping><shipping><country>AT</country><service>Std</service><price>9.95 EUR</price></shipping></entry><entry><id>2</id><price>6.00 EUR</price></entry></feed>", "feed/entry")]
    [InlineData("""<BMECAT><T_NEW_CATALOG><ARTICLE><SUPPLIER_AID>A1</SUPPLIER_AID><ARTICLE_DETAILS><DESCRIPTION_SHORT>Pumpe</DESCRIPTION_SHORT></ARTICLE_DETAILS><ARTICLE_PRICE_DETAILS><ARTICLE_PRICE price_type="net_list"><PRICE_AMOUNT>5</PRICE_AMOUNT><PRICE_CURRENCY>EUR</PRICE_CURRENCY><TAX>0.19</TAX></ARTICLE_PRICE><ARTICLE_PRICE price_type="nrp"><PRICE_AMOUNT>10</PRICE_AMOUNT><PRICE_CURRENCY>EUR</PRICE_CURRENCY><TAX>0.19</TAX></ARTICLE_PRICE></ARTICLE_PRICE_DETAILS></ARTICLE></T_NEW_CATALOG></BMECAT>""", "BMECAT/T_NEW_CATALOG/ARTICLE")]
    public void The_articles_are_the_element_and_not_their_tiers(string xml, string expected) => Assert.Equal(expected, Make.Xml(xml).List);

    [Fact]
    public void Sixty_fitting_devices_do_not_make_a_list_of_devices()
    {
        var fits = string.Join(',', Enumerable.Range(1, 60).Select(i => $$"""{"brand":"Falkner","model":"X{{i}}"}"""));
        Assert.Equal("", Make.Json($$"""[{"nr":"T1","price":10,"fits":[{{fits}}]},{"nr":"T2","price":20,"fits":[{{fits}}]}]""").List);
    }

    [Theory]
    [InlineData("""{"product":{"sku":"P1","price":20,"variants":[{"sku":"P1-S","price":18},{"sku":"P1-L","price":22}]}}""", "product", "product/variants")]
    [InlineData("""{"sku":"P1","price":20,"images":["a.jpg","b.jpg"]}""", "", "images")]
    [InlineData("<export><date>2027-01-01</date><artikel><nr>4711</nr><price>12.50</price><staffel><nr>10</nr><price>11.00</price></staffel><staffel><nr>50</nr><price>9.90</price></staffel></artikel></export>", "export/artikel", "export/artikel/staffel")]
    [InlineData("<rss><channel><title>Shop</title><item><id>1</id><price>5</price><picture>a</picture><picture>b</picture></item></channel></rss>", "rss/channel/item", "rss/channel/item/picture")]
    public void A_file_with_one_article_is_one_row(string text, string article, string inside)
    {
        using var table = text[0] == '<' ? Make.Xml(text) : Make.Json(text);
        Assert.Equal((article, 1), (table.List, table.RowCount));
        Assert.Equal([article, inside], table.Lists.Select(list => list.Id));
    }

    /// <summary>An order with two articles, or an article with two tiers: only a person knows.</summary>
    [Fact]
    public void What_may_be_the_article_can_be_chosen()
    {
        const string json = """{"nr":"A1","name":"Pumpe","rows":[{"nr":"10","price":11},{"nr":"50","price":9.9}]}""";
        Assert.Equal(["", "rows"], Make.Json(json).Lists.Select(list => list.Id));
        Assert.Equal(1, Make.Json(json, new ReadOptions { List = "" }).RowCount);
    }

    [Theory]
    [InlineData("""{"page":1,"total":1,"currency":"EUR","products":[{"sku":"A1","price":5}]}""", "products")]
    [InlineData("""{"id":7,"name":"Falkner","products":[{"name":"Pumpe","price":5},{"name":"Rohr","price":6}]}""", "products")]
    [InlineData("""{"code":200,"message":"ok","data":[{"name":"Pumpe","text":"x"},{"name":"Rohr","text":"y"}]}""", "data")]
    [InlineData("""{"code":200,"message":"ok","data":[{"id":1,"title":"Pumpe","price":5},{"id":2,"title":"Rohr","price":6}]}""", "data")]
    [InlineData("""{"supplier":{"code":"T1","name":"Tannhof"},"products":[{"id":1,"title":"Pumpe","price":5},{"id":2,"title":"Rohr","price":6}]}""", "products")]
    [InlineData("""{"currency_code":"EUR","shop":{"vat_number":"1"},"dishes":[{"name":"Suppe","price":5},{"name":"Salat","price":6}]}""", "dishes")]
    [InlineData("""<catalog number="2027-1"><product id="1"><name>Pumpe</name><price>5</price></product><product id="2"><name>Rohr</name><price>6</price></product></catalog>""", "catalog/product")]
    [InlineData("<l><nummer>7</nummer><position><name>Pumpe</name><preis>5</preis></position><position><name>Rohr</name><preis>6</preis></position></l>", "l/position")]
    public void What_stands_around_the_list_is_no_article(string text, string expected) => Assert.Equal(expected, (text[0] == '<' ? Make.Xml(text) : Make.Json(text)).List);

    /// <summary>The same article in two groups, stores or price lists is ordinary, and so is a single one in a group.</summary>
    [Theory]
    [InlineData("""{"groups":[{"nr":"10","name":"Neu","articles":[{"nr":"A1","name":"Pumpe","price":5},{"nr":"A2","name":"Rohr","price":6}]},{"nr":"20","name":"Sale","articles":[{"nr":"A1","name":"Pumpe","price":5},{"nr":"A2","name":"Rohr","price":6}]}]}""", "groups/articles")]
    [InlineData("""{"stores":[{"code":"N","items":[{"id":1,"price":5},{"id":2,"price":6}]},{"code":"S","items":[{"id":1,"price":5},{"id":2,"price":6}]}]}""", "stores/items")]
    [InlineData("""{"categories":[{"code":"A","products":[{"id":1,"title":"Pumpe","price":5},{"id":2,"title":"Rohr","price":6}]},{"code":"B","products":[{"id":3,"title":"Muffe","price":7}]}]}""", "categories/products")]
    [InlineData("""{"menu":[{"nr":1,"name":"Suppen","dishes":[{"name":"Linsen","price":5},{"name":"Tomate","price":6}]},{"nr":2,"name":"Salate","dishes":[{"name":"Gurke","price":4}]}]}""", "menu/dishes")]
    [InlineData("""{"priceLists":[{"id":"A","prices":[{"sku":"A1","price":5},{"sku":"A2","price":6}]},{"id":"B","prices":[{"sku":"A1","price":7},{"sku":"A2","price":8}]}]}""", "priceLists/prices")]
    [InlineData("<l><gruppen><gruppe><nr>10</nr><name>Pumpen</name><artikel><artikelnr>A1</artikelnr><name>Pumpe</name><preis>5</preis></artikel></gruppe></gruppen></l>", "l/gruppen/gruppe/artikel")]
    [InlineData("""<l><gruppe nr="10"><artikel nr="A1"><preis>5</preis></artikel><artikel nr="A2"><preis>6</preis></artikel></gruppe><gruppe nr="20"><artikel nr="A1"><preis>5</preis></artikel><artikel nr="A2"><preis>6</preis></artikel></gruppe></l>""", "l/gruppe/artikel")]
    public void Articles_may_come_again_in_the_next_group(string text, string expected) => Assert.Equal(expected, (text[0] == '<' ? Make.Xml(text) : Make.Json(text)).List);

    /// <summary>With a single article nothing repeats, so the numbers of its prices look like numbers of articles.</summary>
    [Theory]
    [InlineData("""{"items":[{"sku":"A1","name":"Pumpe","prices":[{"customerGroupCode":"B2B","price":5},{"customerGroupCode":"B2C","price":6}]}]}""", "items")]
    [InlineData("""{"products":[{"sku":"A1","stock":[{"warehouse_code":"N","price":5},{"warehouse_code":"S","price":6}]}]}""", "products")]
    [InlineData("<l><artikel><nr>4711</nr><name>Pumpe</name><staffel><nr>1</nr><preis>5</preis></staffel><staffel><nr>10</nr><preis>4</preis></staffel></artikel></l>", "l/artikel")]
    [InlineData("<l><product><item_no>A1</item_no><name>Pumpe</name><break><no>1</no><qty>1</qty><price>5</price></break><break><no>2</no><qty>10</qty><price>4</price></break></product></l>", "l/product")]
    [InlineData("""{"sku":"A1","name":"Pumpe","prices":[{"id":1,"name":"Händler","price":5},{"id":2,"name":"Endkunde","price":6}]}""", "")]
    [InlineData("""{"id":7,"name":"Pumpe","price":5,"prices":[{"id":1,"name":"Händler","price":5},{"id":2,"name":"Endkunde","price":6}]}""", "")]
    [InlineData("""{"id":7,"name":"Pumpe","prices":[{"id":1,"from":1,"price":5},{"id":2,"from":10,"price":4}]}""", "")]
    [InlineData("""{"id":7,"name":"Pumpe","prices":[{"group":"Händler","price":5},{"group":"Endkunde","price":6}]}""", "")]
    public void The_prices_of_a_single_article_are_no_articles(string text, string expected) => Assert.Equal(expected, (text[0] == '<' ? Make.Xml(text) : Make.Json(text)).List);

    /// <summary>A number and a name at the top of the file are those of the list or the customer, whatever the list below is called and however few articles it has.</summary>
    [Theory]
    [InlineData("""{"id":7,"name":"Händler","currency":"EUR","prices":[{"id":101,"name":"Pumpe","price":5},{"id":102,"name":"Rohr","price":6}]}""", "prices")]
    [InlineData("""{"supplier":{"id":"T1","name":"Tannhof"},"prices":[{"nr":"A1","price":5},{"nr":"A2","price":6}]}""", "prices")]
    [InlineData("""{"id":7,"name":"Händler","prices":[{"sku":"A1","name":"Pumpe","price":5}]}""", "prices")]
    [InlineData("""{"id":7,"name":"Händler","customerPrices":[{"id":101,"price":5}]}""", "customerPrices")]
    [InlineData("""{"id":7,"name":"Händler","prices":[{"nr":"A1","qty":1,"price":5},{"nr":"A1","qty":10,"price":4},{"nr":"A2","qty":1,"price":6},{"nr":"A2","qty":10,"price":5}]}""", "prices")]
    [InlineData("""{"id":7,"name":"Händler","pricelist":[{"material":"10004711","price":5},{"material":"10004712","price":6}]}""", "pricelist")]
    [InlineData("""{"priceLists":[{"id":1,"name":"Händler","prices":[{"id":101,"name":"Pumpe","price":5},{"id":102,"name":"Rohr","price":6}]},{"id":2,"name":"Endkunde","prices":[{"id":101,"name":"Pumpe","price":7},{"id":102,"name":"Rohr","price":8}]}]}""", "priceLists/prices")]
    [InlineData("""<Preisliste nr="7" name="Händler"><Preis nr="A1" text="Rohr" netto="12.50"/><Preis nr="A2" text="Bogen" netto="13.50"/></Preisliste>""", "Preisliste/Preis")]
    [InlineData("<Preisliste><Nr>7</Nr><Name>Händler</Name><Preis><Nr>A1</Nr><Netto>12.50</Netto></Preis><Preis><Nr>A2</Nr><Netto>13.50</Netto></Preis></Preisliste>", "Preisliste/Preis")]
    public void A_list_called_prices_may_hold_the_articles(string text, string expected) => Assert.Equal(expected, (text[0] == '<' ? Make.Xml(text) : Make.Json(text)).List);

    [Theory]
    [InlineData("""{"data":[{"id":3,"name":"Pumpe","mainDetail":{"number":"A1","ean":"4012345678901","price":5}},{"id":4,"name":"Rohr","mainDetail":{"number":"A2","ean":"4012345678918","price":6}}]}""", "data")]
    [InlineData("""{"records":[{"id":"r1","fields":{"sku":"A1","name":"Pumpe","price":5}},{"id":"r2","fields":{"sku":"A2","name":"Rohr","price":6}}]}""", "records/fields")]
    [InlineData("""{"groups":[{"id":1,"name":"Pumpen","article":{"sku":"A1","name":"Pumpe","price":5}},{"id":2,"name":"Rohre","article":{"sku":"A2","name":"Rohr","price":6}}]}""", "groups/article")]
    public void An_object_in_an_article_with_number_and_name_is_a_part_of_it(string json, string expected) => Assert.Equal(expected, Make.Json(json).List);

    [Theory]
    [InlineData("""{"products":[{"id":1,"name":"Tisch","variants":[{"material":"Holz","price":5},{"material":"Stahl","price":6}]},{"id":2,"name":"Bank","variants":[{"material":"Holz","price":7}]}]}""", "products")]
    [InlineData("""{"products":[{"id":1,"name":"Rohr","variants":[{"material":"S235","price":5},{"material":"S355","price":6}]},{"id":2,"name":"Träger","variants":[{"material":"S235","price":7},{"material":"S355","price":8}]}]}""", "products")]
    public void What_an_article_is_made_of_is_not_its_number(string json, string expected) => Assert.Equal(expected, Make.Json(json).List);

    [Fact]
    public void Thousands_of_articles_in_one_category_are_no_columns()
    {
        var items = string.Concat(Enumerable.Range(1, 20_000).Select(i => $"<item><nr>{i}</nr></item>"));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        using var table = Make.Xml($"""<shop><category name="A">{items}</category><category name="B"><item><nr>x</nr></item></category></shop>""");
        Assert.Equal(("shop/category/item", 20_001), (table.List, table.RowCount));

        // the categories as rows are too wide, and that is not the fault of the file
        var tooWide = Assert.Throws<ReadException>(() => Make.Xml($"<shop><category>{items}</category></shop>", new ReadOptions { List = "shop/category" }));
        Assert.Equal(ReadProblem.TooWide, tooWide.Problem);
        Assert.Contains(tooWide.Lists, list => list.Id == "shop/category/item");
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

    /// <summary>The usual price, a special one, the same kind twice, a kind with a capital letter: a column holds one kind of price all the same.</summary>
    [Theory]
    [InlineData("""<price type="net">10</price><price type="gross">12</price>""", """<price type="gross">24</price>""", """<price type="net">5</price><price type="net">4</price>""", "price (net), price (gross), price (net)_2", "10|12|;|24|;5||4")]
    [InlineData("""<price>10</price><price type="special">8</price>""", """<price type="special">16</price><price>20</price>""", "<price>5</price>", "price, price (special)", "10|8;20|16;5|")]
    [InlineData("""<price type="">10</price><price type="gross">12</price>""", """<price type="gross">24</price>""", """<price type="Gross">6</price>""", "price, price (gross)", "10|12;|24;|6")]
    [InlineData("""<price type="net" qty="1">10</price><price type="net" qty="10">9</price>""", """<price type="gross" qty="1">24</price><price type="gross" qty="10">22</price>""", """<price type="net" qty="1">5</price>""", "price (net, 1), price (net, 10), price (gross, 1), price (gross, 10)", "10|9||;||24|22;5|||")]
    [InlineData("""<price qty="1" unit="Stk">5</price><price qty="10" unit="Stk">4</price>""", """<price qty="1" unit="m">6</price><price qty="10" unit="m">5</price>""", """<price qty="1" unit="m">7</price>""", "price (1), price (1)@unit, price (10), price (10)@unit", "5|Stk|4|Stk;6|m|5|m;7|m||")]
    [InlineData("""<tier price="4" qty="1"/><tier price="3" qty="10"/>""", """<tier price="4" qty="1"/><tier price="3" qty="10"/>""", """<tier price="5" qty="1"/>""", "tier (1), tier (1)@price, tier (10), tier (10)@price", "|4||3;|4||3;|5||")]
    [InlineData("""<stock qty="5" loc="Nord"/><stock qty="0" loc="Sued"/>""", """<stock qty="0" loc="Nord"/><stock qty="5" loc="Sued"/>""", """<stock qty="5" loc="Nord"/>""", "stock (Nord), stock (Nord)@qty, stock (Sued), stock (Sued)@qty", "|5||0;|0||5;|5||")]
    [InlineData("""<param name="Farbe">rot</param><param name="Farbe">blau</param><param name="Mass">10</param>""", """<param name="Mass">20</param><param name="Farbe">rot</param>""", """<param name="Farbe">rot</param>""", "param (Farbe), param (Farbe)_2, param (Mass)", "rot|blau|10;rot||20;rot||")]
    [InlineData("""<image>a</image><image>b</image><image type="main">c</image>""", """<image type="main">d</image><image>e</image>""", "<image>f</image>", "image, image_2, image (main)", "a|b|c;e||d;f||")]
    [InlineData("""<image name="a1-front.jpg">1</image><image name="a1-back.jpg">2</image>""", """<image name="a2-front.jpg">3</image>""", """<image name="a3-front.jpg">4</image>""", "image, image@name, image_2, image_2@name", "1|a1-front.jpg|2|a1-back.jpg;3|a2-front.jpg||;4|a3-front.jpg||")]
    [InlineData("""<flag type="new"/><flag type="sale"/>""", """<flag type="sale"/>""", "<fits/>", "flag (new), flag (sale), fits", "new|sale|;|sale|")]
    public void Every_kind_has_its_own_column(string first, string second, string third, string names, string lines)
    {
        using var table = Make.Xml($"<l><a>{first}</a><a>{second}</a><a>{third}</a></l>", new ReadOptions { List = "l/a" });
        Assert.Equal(names, string.Join(", ", table.Names()));
        Assert.Equal(lines, string.Join(';', table.Lines()));
    }

    [Fact]
    public void A_long_name_or_too_many_of_them_do_not_spoil_the_others()
    {
        var longName = new string('x', 61);
        using var few = Make.Xml($"""<l><a><p name="Farbe">rot</p><p name="Mass">10</p></a><a><p name="{longName}">80</p><p name="Mass">20</p></a></l>""");
        Assert.Equal(["p (Farbe)", "p (Mass)", "p", "p@name"], few.Names());

        var rows = Enumerable.Range(1, 300).Select(i => $"""<a><p name="Kennwert {i}">x</p><p name="Farbe">rot</p></a>""");
        using var many = Make.Xml($"<l>{string.Concat(rows)}</l>");
        Assert.Equal(300, many.Columns[many.IndexOf("p (Farbe)")].Filled);
        Assert.Equal(300 - 199, many.Columns[many.IndexOf("p@name")].Filled);
    }

    [Theory]
    [InlineData("ISO8859-1", 1252, "12,50 €")]
    [InlineData("iso_8859-1", 1252, "12,50 €")]
    [InlineData("ISO-8859-15", 1252, "„12,50 €“")]
    [InlineData("ISO-8859-15", 28605, "12,50 €")]
    [InlineData("ISO-8859-2", 1250, "Łódź 5 €")]
    public void The_euro_sign_shows_which_encoding_it_really_is(string declared, int real, string text)
    {
        _ = Make.Windows1252;
        Assert.Equal([text, "x"], Make.File(Encoding.GetEncoding(real).GetBytes($"<?xml version=\"1.0\" encoding=\"{declared}\"?><l><a><t>{text}</t></a><a><t>x</t></a></l>"), "list.xml").Lines());
    }

    [Theory]
    [InlineData("\r\n")]
    [InlineData("\uFEFF\n\n")]
    [InlineData("\n\uFEFF")]
    [InlineData("\uFEFF\uFEFF")]
    public void Nothing_in_front_of_xml_does_harm(string front)
    {
        const string xml = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<l>\n<e>1</e>";
        Assert.Equal(["1", "2"], Make.Xml(front + xml + "<e>2</e></l>").Lines());
        Assert.Equal($"line {3 + front.Count(c => c == '\n')}", Assert.Throws<ReadException>(() => Make.Xml(front + xml + "</f>")).Detail);
    }

    [Theory]
    [InlineData("list.xml", """[{"nr":"1"},{"nr":"2"}]""", FileKind.Json)]
    [InlineData("list.json", "<l><a><nr>1</nr></a><a><nr>2</nr></a></l>", FileKind.Xml)]
    [InlineData("list.csv", "<!-- a --><l><a><nr>1</nr></a><a><nr>2</nr></a></l>\n", FileKind.Xml)]
    [InlineData("list.csv", "<b>nr</b>\n1\n2", FileKind.Delimited)]
    public void Json_and_xml_are_known_by_their_first_character(string name, string text, FileKind kind)
    {
        using var table = Make.File(Encoding.UTF8.GetBytes(text), name);
        Assert.Equal(kind, table.Kind);
        Assert.Equal(["1", "2"], table.Lines());
        Assert.Equal(ReadProblem.Damaged, Make.Fails("Unauthorized"u8.ToArray(), "list.json"));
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
    public void The_namespace_of_the_file_does_not_get_into_a_text()
    {
        using var table = Make.Xml("""<l xmlns="urn:l" xmlns:g="urn:g"><a><t>Farbe <b g:x="1 &amp; 2">rot</b></t><size><w>10</w><h/></size><g:ship><g:country>DE</g:country></g:ship></a><a><t>x</t></a></l>""");
        Assert.Equal(["""Farbe <b x="1 &amp; 2">rot</b>|<w>10</w><h />|<country>DE</country>""", "x||"], table.Lines());
    }

    [Fact]
    public void Broken_xml_names_the_line()
    {
        var error = Assert.Throws<ReadException>(() => Make.Xml("<list>\n<e>1</e>\n<e>2</f>\n</list>"));
        Assert.Equal(ReadProblem.Damaged, error.Problem);
        Assert.Equal("line 3", error.Detail);
    }
}
