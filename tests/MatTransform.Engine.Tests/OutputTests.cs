using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Values;
using MatTransform.Engine.Writing;

namespace MatTransform.Engine.Tests;

public sealed class OutputTests
{
    private static readonly TargetField[] Fields =
    [
        Make.Field("nr"), Make.Field("text"), Make.Field("menge", FieldType.WholeNumber), Make.Field("kg", FieldType.Number), Make.Field("preis", FieldType.Money),
        Make.Field("ab", FieldType.Date), Make.Field("um", FieldType.DateTime), Make.Field("da", FieldType.YesNo),
    ];

    private static SourceTable Table => Make.Csv("nr;text;menge;kg;preis;ab;um;da\n007;Tür \"groß\"; 1.000;0,420;12,5;31.01.2027;31.01.2027 08:15;ja\nB2;;;;;;;nein");

    [Fact]
    public void Csv()
    {
        Assert.Equal(""""
            nr;text;menge;kg;preis;ab;um;da
            007;"Tür ""groß""";1000;0,42;12,50;2027-01-31;2027-01-31T08:15:00;1
            B2;;;;;;;0

            """".ReplaceLineEndings("\n"), Make.Write(new CsvFormat(), Table, Fields));
    }

    [Fact]
    public void Csv_with_other_settings()
    {
        var format = new CsvFormat { Delimiter = "~|~", Header = false, DecimalSign = '.', Quotes = CsvQuotes.Text, DatePattern = "TT.MM.JJ hh:mm", Yes = "Ja", No = "Nein", WindowsLineEnds = false };
        Assert.Equal(""""
            "007"~|~"Tür ""groß"""~|~1000~|~0.42~|~12.50~|~31.01.27 00:00~|~31.01.27 08:15~|~Ja
            "B2"~|~""~|~~|~~|~~|~~|~~|~Nein

            """".ReplaceLineEndings("\n"), Make.Write(format, Table, Fields));
    }

    [Fact]
    public void Csv_puts_quotes_where_they_are_needed()
    {
        using var table = Make.Csv("a,b,c\n\"x;y\",\" Rand\",\"zwei\nZeilen\"");
        Assert.Equal("a;b;c\n\"x;y\";\" Rand\";\"zwei\nZeilen\"\n", Make.Write(new CsvFormat(), table));
        Assert.Equal("\"a\"\n\"1\"\n", Make.Write(new CsvFormat { Quotes = CsvQuotes.Always }, Make.Csv("a\n1", new ReadOptions { HeaderRow = 1 })));
    }

    [Theory]
    [InlineData("=HYPERLINK(1)", "'=HYPERLINK(1)")]
    [InlineData("@SUM(1)", "'@SUM(1)")]
    [InlineData("-1+cmd", "'-1+cmd")]
    [InlineData("+A1", "'+A1")]
    [InlineData("\"\t=1\"", "'\t=1")]
    [InlineData("\"\n=1\"", "\"'\n=1\"")]
    [InlineData("-12,50", "-12,50")]
    [InlineData("+49 30 1234", "+49 30 1234")]
    [InlineData("a=1", "a=1")]
    [InlineData("-", "-")]
    public void A_text_that_Excel_would_run_gets_a_mark_in_front(string cell, string expected)
    {
        var options = new ReadOptions { HeaderRow = 1, Delimiter = ';' };
        Assert.Equal($"a;b\n{expected};x\n", Make.Write(new CsvFormat { GuardFormulas = true }, Make.Csv($"a;b\n{cell};x", options)));
        Assert.Equal($"a;b\n{expected.Replace("'", "", StringComparison.Ordinal)};x\n", Make.Write(new CsvFormat(), Make.Csv($"a;b\n{cell};x", options)));
    }

    [Fact]
    public void Marks_in_front_of_formulas_are_counted_and_never_change_a_number()
    {
        TargetField[] fields = [Make.Field("=a"), Make.Field("b", FieldType.Money), Make.Field("c", FieldType.YesNo)];
        using var table = Make.Csv("=a;b;c\n=1;-1;ja\n\uFF1D2;-2;nein", new ReadOptions { HeaderRow = 1, Delimiter = ';' });
        var run = Make.Run(table, fields: fields);
        using var stream = new MemoryStream();
        var format = new CsvFormat { GuardFormulas = true, Encoding = OutputEncoding.Windows1252, WindowsLineEnds = false, Yes = "-ja", No = "=nein" };
        var result = OutputWriter.Write(stream, new Output("x", format) { AllOtherFields = true }, run.Fields, run.Rows());

        // the wide equals sign is a real one in the old encoding
        Assert.Equal("=a;b;c\n'=1;-1,00;-ja\n'=2;-2,00;=nein\n", Make.Windows1252.GetString(stream.ToArray()));
        Assert.Equal(2, result.GuardedCells);
    }

    [Fact]
    public void Characters_the_old_encoding_does_not_know_are_named()
    {
        using var table = Make.Csv("a;b\nPreis €;Łódź");
        var run = Make.Run(table);
        using var stream = new MemoryStream();
        var result = OutputWriter.Write(stream, new Output("x", new CsvFormat { Encoding = OutputEncoding.Windows1252 }) { AllOtherFields = true }, run.Fields, run.Rows());
        Assert.Equal(["Ł", "ź"], result.ChangedCharacters.Select(rune => rune.ToString()));
        Assert.Equal("a;b\r\nPreis €;Lódz\r\n", Make.Windows1252.GetString(stream.ToArray()));
    }

    [Theory]
    [InlineData(OutputEncoding.Windows1252, "Łź")]
    [InlineData(OutputEncoding.Utf8, "")]
    public void They_are_known_before_anything_is_written(OutputEncoding encoding, string expected) =>
        Assert.Equal(expected, string.Concat(OutputWriter.Unknown(new CsvFormat { Encoding = encoding }, "€öŁź".EnumerateRunes())));

    [Fact]
    public void What_was_written_can_be_read_again()
    {
        using var table = Make.Csv("a;b\n\"Rohr 1/2\"\" lang;\";\"x\ny\"\n2;\" z\"");
        using var again = Make.File([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(Make.Write(new CsvFormat(), table))], "again.csv");
        Assert.Equal(table.Lines(), again.Lines());
        using var json = Make.Json(Make.Write(new JsonFormat(), table));
        Assert.Equal(table.Lines(), json.Lines());
        using var xml = Make.Xml(Make.Write(new XmlFormat(), table));
        Assert.Equal(table.Lines(), xml.Lines());
    }

    [Fact]
    public void Json()
    {
        Assert.Equal(
            """[{"nr":"007","text":"Tür \"groß\"","menge":1000,"kg":0.42,"preis":12.50,"ab":"2027-01-31","um":"2027-01-31T08:15:00","da":true},{"nr":"B2","da":false}]""",
            Make.Write(new JsonFormat { Indented = false }, Table, Fields));
    }

    [Theory]
    [InlineData(EmptyFields.LeaveOut, """[{"nr":"1"}]""")]
    [InlineData(EmptyFields.Empty, """[{"nr":"1","text":null,"menge":null,"da":null}]""")]
    [InlineData(EmptyFields.EmptyText, """[{"nr":"1","text":"","menge":"","da":""}]""")]
    [InlineData(EmptyFields.ZeroOrEmptyText, """[{"nr":"1","text":"","menge":0,"da":false}]""")]
    public void Json_has_four_ways_for_empty_fields(EmptyFields empty, string expected) =>
        Assert.Equal(expected, Make.Write(new JsonFormat { Indented = false, EmptyFields = empty }, Make.Csv("nr;text;menge;da\n1;;;", new ReadOptions { HeaderRow = 1 }), Fields[0], Fields[1], Fields[2], Fields[7]));

    [Fact]
    public void Json_umlauts_as_code()
    {
        var json = Make.Write(new JsonFormat { AsciiOnly = true, Indented = false }, Make.Csv("a\nTür", new ReadOptions { HeaderRow = 1 }));
        Assert.Contains("T\\u00fcr", json, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Tür", JsonDocument.Parse(json).RootElement[0].GetProperty("a").GetString());
    }

    [Theory]
    [InlineData("""{"v":1,"data":{"x":null,"items":[]},"more":[]}""", null, """{"v":1,"data":{"x":null,"items":[{"a":"1"}]},"more":[]}""")]
    [InlineData("""{"v":1,"data":{"items":[]},"more":[]}""", "more", """{"v":1,"data":{"items":[]},"more":[{"a":"1"}]}""")]
    [InlineData("""{"data":{"items":null}}""", "data/items", """{"data":{"items":[{"a":"1"}]}}""")]
    [InlineData("[]", null, """[{"a":"1"}]""")]
    [InlineData("\uFEFF[]", null, """[{"a":"1"}]""")] // the mark of a file, nobody can see it
    [InlineData("""{/* hier */"items":[]}""", null, """{"items":[{"a":"1"}]}""")]
    public void Json_template(string template, string? path, string expected) =>
        Assert.Equal(expected, Make.Write(new JsonFormat { Indented = false, Template = template, Path = path }, Make.Csv("a\n1", new ReadOptions { HeaderRow = 1 })));

    [Fact]
    public void Xml()
    {
        Assert.Equal("""
            <?xml version="1.0" encoding="utf-8"?>
            <root>
              <items>
                <item>
                  <nr>007</nr>
                  <text>Tür "groß"</text>
                  <menge>1000</menge>
                  <kg>0.42</kg>
                  <preis>12.50</preis>
                  <ab>2027-01-31</ab>
                  <um>2027-01-31T08:15:00</um>
                  <da>1</da>
                </item>
                <item>
                  <nr>B2</nr>
                  <da>0</da>
                </item>
              </items>
            </root>
            """.ReplaceLineEndings("\n"), Make.Write(new XmlFormat { Path = "root/items", Element = "item" }, Table, Fields));
    }

    [Theory]
    [InlineData("""<import v="1"><head><s>x</s></head><items/></import>""", null, """<import v="1"><head><s>x</s></head><items><article><a>1 &lt; 2</a></article></items></import>""")]
    [InlineData("""<import><one/><two/></import>""", "import/two", """<import><one /><two><article><a>1 &lt; 2</a></article></two></import>""")]
    [InlineData("\uFEFF<import/>", null, """<import><article><a>1 &lt; 2</a></article></import>""")]
    [InlineData("""<shops><shop/><shop><items/></shop></shops>""", "shops/shop/items", """<shops><shop /><shop><items><article><a>1 &lt; 2</a></article></items></shop></shops>""")]
    [InlineData("""<i:import xmlns:i="urn:i" xmlns="urn:d"><i:items i:x="1"/></i:import>""", null, """<i:import xmlns:i="urn:i" xmlns="urn:d"><i:items i:x="1"><article><a>1 &lt; 2</a></article></i:items></i:import>""")]
    public void Xml_template(string template, string? path, string expected) =>
        Assert.Equal("""<?xml version="1.0" encoding="utf-8"?>""" + expected, Make.Write(new XmlFormat { Indented = false, Template = template, Path = path }, Make.Csv("a\n1 < 2", new ReadOptions { HeaderRow = 1 })));

    [Fact]
    public void Xml_takes_any_name_and_any_character()
    {
        TargetField[] fields = [new("a", "a", "Preis netto", FieldType.Text), new("b", "b", "2nd", FieldType.Text), new("c", "c", "€", FieldType.Text)];
        var xml = XDocument.Parse(Make.Write(new XmlFormat { Element = "1 2" }, Make.Csv("a;b;c\nx\u0001y;😀;z"), fields));
        Assert.Equal(["Preisnetto", "_2nd", "field"], xml.Root!.Element("_12")!.Elements().Select(element => element.Name.LocalName));
        Assert.Equal(["x y", "😀", "z"], xml.Root!.Element("_12")!.Elements().Select(element => element.Value));
    }

    public static TheoryData<OutputFormat, OutputProblem> Wrong => new()
    {
        { new JsonFormat { Template = "{ nope" }, OutputProblem.TemplateInvalid },
        { new JsonFormat { Template = """{ "items": [1] }""" }, OutputProblem.NoPlaceForRows },
        { new JsonFormat { Template = """{ "items": [] }""", Path = "data/items" }, OutputProblem.PathMissing },
        { new XmlFormat { Template = "<a><b></a>" }, OutputProblem.TemplateInvalid },
        { new XmlFormat { Template = "<a>x</a>" }, OutputProblem.NoPlaceForRows },
        { new XmlFormat { Template = "<a><b/></a>", Path = "a/c" }, OutputProblem.PathMissing },
        { new XmlFormat { Template = """<!DOCTYPE a [<!ENTITY x "y">]><a/>""" }, OutputProblem.TemplateInvalid },
        { new JsonFormat { Template = """{"meta":{"a":1,"a":2},"items":[]}""" }, OutputProblem.TemplateInvalid },
        { new JsonFormat { Template = """{"shop":{"name":"Shop"}}""", Path = "shop" }, OutputProblem.NoPlaceForRows },
        { new JsonFormat { Template = """{"items":[1]}""", Path = "items" }, OutputProblem.NoPlaceForRows },
        { new CsvFormat { DatePattern = "dd.MM.yyyy" }, OutputProblem.DatePatternInvalid },
    };

    [Theory]
    [MemberData(nameof(Wrong))]
    public void A_wrong_template_is_noticed_before_anything_is_written(OutputFormat format, OutputProblem expected)
    {
        var run = Make.Run(Make.Csv("a;b\n1;2"));
        using var stream = new MemoryStream();
        Assert.Equal(expected, Assert.Throws<OutputException>(() => OutputWriter.Write(stream, new Output("x", format) { AllOtherFields = true }, run.Fields, run.Rows())).Problem);
        Assert.Equal(0, stream.Length);
    }

    [Fact]
    public void What_a_template_holds_stays()
    {
        using var table = Make.Csv("a\n1", new ReadOptions { HeaderRow = 1 });
        Assert.Equal(
            """<?xml version="1.0" encoding="utf-8"?><rss><channel><title>Shop</title><item><a>1</a></item></channel></rss>""",
            Make.Write(new XmlFormat { Indented = false, Element = "item", Path = "rss/channel", Template = "<rss><channel><title>Shop</title></channel></rss>" }, table));
        Assert.Equal(
            """<?xml version="1.0" encoding="utf-8"?><!-- Lieferung 7 --><?xml-stylesheet type="text/xsl" href="a.xsl"?><!DOCTYPE cat SYSTEM "cat.dtd"><cat><!-- hier --><items><!-- und hier --><article><a>1</a></article></items></cat>""",
            Make.Write(new XmlFormat { Indented = false, Template = """<?xml version="1.0"?><!-- Lieferung 7 --><?xml-stylesheet type="text/xsl" href="a.xsl"?><!DOCTYPE cat SYSTEM "cat.dtd"><cat><!-- hier --><items><!-- und hier --></items></cat>""" }, table));
        Assert.Equal("""[{"a":"1"}]""", Make.Write(new JsonFormat { Indented = false, Template = " " }, table));
    }

    [Fact]
    public void Names_that_fall_together_are_refused()
    {
        TargetField[] same = [new("a", "Netto", "price", FieldType.Text), new("b", "Brutto", "price", FieldType.Text)];
        TargetField[] similar = [new("a", "Netto", "Preis €", FieldType.Text), new("b", "Brutto", "Preis %", FieldType.Text)];
        TargetField[] nameless = [new("a", "Netto", " ", FieldType.Text), new("b", "Brutto", "price", FieldType.Text)];
        Assert.Equal((OutputProblem.NameTwice, "price"), Fails(new JsonFormat(), same));
        Assert.Equal((OutputProblem.NameTwice, "Preis"), Fails(new XmlFormat(), similar));
        Assert.Equal((OutputProblem.NameEmpty, "Netto"), Fails(new JsonFormat(), nameless));
        Assert.Equal((OutputProblem.NameEmpty, "Netto"), Fails(new XmlFormat(), nameless));

        static (OutputProblem, string?) Fails(OutputFormat format, TargetField[] fields)
        {
            var error = Assert.Throws<OutputException>(() => Make.Write(format, Make.Csv("a;b\n1;2", new ReadOptions { HeaderRow = 1 }), fields));
            return (error.Problem, error.Detail);
        }
    }

    [Fact]
    public void A_prefix_of_the_template_is_used()
    {
        TargetField[] fields = [new("a", "a", "title", FieldType.Text), new("b", "b", "g:price", FieldType.Text)];
        Assert.Equal(
            """<?xml version="1.0" encoding="utf-8"?><rss xmlns:g="urn:g"><channel><item><title>1</title><g:price>2</g:price></item></channel></rss>""",
            Make.Write(new XmlFormat { Indented = false, Element = "item", Template = """<rss xmlns:g="urn:g"><channel/></rss>""" }, Make.Csv("a;b\n1;2", new ReadOptions { HeaderRow = 1 }), fields));
    }

    [Fact]
    public void Xmlns_is_no_prefix()
    {
        TargetField[] fields = [new("a", "a", "xmlns:x", FieldType.Text), new("b", "b", "xml:lang", FieldType.Text)];
        Assert.Contains("<xmlnsitem><xmlnsx>1</xmlnsx><xml:lang>2</xml:lang></xmlnsitem>", Make.Write(new XmlFormat { Indented = false, Element = "xmlns:item" }, Make.Csv("a;b\n1;2", new ReadOptions { HeaderRow = 1 }), fields), StringComparison.Ordinal);
    }

    [Fact]
    public void A_control_character_becomes_a_blank_and_is_named()
    {
        var run = Make.Run(Make.Csv("a;b\nM8\u001f8 mm;Zeile 1\u000bZeile 2"));
        using var stream = new MemoryStream();
        var result = OutputWriter.Write(stream, new Output("x", new XmlFormat { Indented = false }) { AllOtherFields = true }, run.Fields, run.Rows());
        Assert.Contains("<a>M8 8 mm</a><b>Zeile 1 Zeile 2</b>", Encoding.UTF8.GetString(stream.ToArray()), StringComparison.Ordinal);
        Assert.Equal([0x0B, 0x1F], result.ChangedCharacters.Select(rune => rune.Value));
    }

    [Theory]
    [InlineData("尺寸；颜色", "\"??;??\"")]
    [InlineData("24＂", "\"24\"\"\"")]
    [InlineData("😀", "??")]
    public void A_letter_that_becomes_a_delimiter_does_not_move_the_price(string text, string expected)
    {
        var run = Make.Run(Make.Csv($"sku;name;price\nA1;{text};12,50"));
        using var stream = new MemoryStream();
        OutputWriter.Write(stream, new Output("x", new CsvFormat { Encoding = OutputEncoding.Windows1252, Header = false }) { AllOtherFields = true }, run.Fields, run.Rows());
        Assert.Equal($"A1;{expected};12,50\r\n", Make.Windows1252.GetString(stream.ToArray()));
    }

    [Fact]
    public void A_part_of_a_long_delimiter_needs_quotes_too() =>
        Assert.Equal("a||b\n\"Rohr|\"||12,50\n", Make.Write(new CsvFormat { Delimiter = "||" }, Make.Csv("a;b\nRohr|;12,50")));

    /// <summary>Excel and JSON hold them as numbers, and nobody writes 10.001 for an order number.</summary>
    [Fact]
    public void An_order_number_and_an_EAN_go_out_as_their_digits()
    {
        using var table = Make.Sheet([["nr", "ean", "price"], [10001, 4001234500010m, 1234.5]]);
        TargetField[] fields = [Make.Field("nr"), Make.Field("ean", FieldType.Gtin), Make.Field("price", FieldType.Money)];
        Assert.Equal("10001;4001234500010;1234,50\n", Make.Write(new CsvFormat { Header = false }, table, fields));
        Assert.Equal("""[{"nr":"10001","ean":"4001234500010","price":1234.50}]""", Make.Write(new JsonFormat { Indented = false }, table, fields));
        Assert.Contains("<nr>10001</nr><ean>4001234500010</ean><price>1234.50</price>", Make.Write(new XmlFormat { Indented = false }, table, fields), StringComparison.Ordinal);
    }

    [Fact]
    public void Text_fields_write_numbers_dates_and_yes_like_the_others()
    {
        using var table = Make.Sheet([["size", "ab", "um", "da", "price"], [12.5, new DateTime(2027, 1, 31), new DateTime(2027, 1, 31, 8, 15, 0), true, 12.5]]);
        TargetField[] fields = [Make.Field("size"), Make.Field("ab"), Make.Field("um"), Make.Field("da"), Make.Field("price", FieldType.Money)];
        Assert.Equal("12,5;31.01.2027;31.01.2027;Ja;12,50\n", Make.Write(new CsvFormat { Header = false, DatePattern = "TT.MM.JJJJ", Yes = "Ja" }, table, fields));
        Assert.Equal("""[{"size":"12.5","ab":"2027-01-31","um":"2027-01-31T08:15:00","da":"true","price":12.50}]""", Make.Write(new JsonFormat { Indented = false }, table, fields));
        Assert.Contains("<size>12.5</size><ab>2027-01-31</ab><um>2027-01-31T08:15:00</um><da>1</da>", Make.Write(new XmlFormat { Indented = false }, table, fields), StringComparison.Ordinal);
    }

    [Fact]
    public void A_listed_field_that_is_gone_stops_the_output()
    {
        var run = Make.Run(Make.Csv("sku;price\nA1;12,50"));
        var error = Assert.Throws<OutputException>(() => OutputWriter.Write(new MemoryStream(), new Output("x", new CsvFormat { Header = false }) { Fields = ["sku", "stock", "price"] }, run.Fields, run.Rows()));
        Assert.Equal((OutputProblem.FieldMissing, "stock"), (error.Problem, error.Detail));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("TT.MM.JJJJ hh:mm:ss", true)]
    [InlineData("JJJJ-MM-TTThh:mm", true)]
    [InlineData("Tag TT", true)]
    [InlineData("hh:mm Uhr", true)]
    [InlineData("dd.MM.yyyy", false)]
    [InlineData("tt.mm.jjjj", false)]
    [InlineData("T.M.JJJJ", false)]
    [InlineData("DD/MM/YYYY", false)]
    [InlineData("TT.mm.JJJJ", false)]
    [InlineData("TT.MM.JJJJ hh:MM", false)]
    [InlineData("TT.MM.JJJJ HH:mm", false)]
    [InlineData("heute", false)]
    [InlineData("gültig ab TT.MM.JJJJ um hh:mm Uhr", true)]
    [InlineData("JJJJMMTThhmmss", true)]
    [InlineData("Sommer JJJJ", true)]
    [InlineData("TT. MMMM JJJJ", false)]
    [InlineData("TTTT, TT.MM.JJJJ", false)]
    [InlineData("TT.MM.JJJJJJ", false)]
    [InlineData("JJJJ-MM-TTThh:mm:ss.fffZ", false)]
    [InlineData("JJJJ-MM-TTThh:mm:sszzz", false)]
    [InlineData("JJJJ-MM-TT'T'hh:mm", false)]
    [InlineData("KWJJ", false)]
    [InlineData("hhmin TT", false)]
    public void Wrong_date_patterns_are_noticed(string? pattern, bool valid) => Assert.Equal(valid, DatePattern.IsValid(pattern));

    [Fact]
    public void Fields_in_the_order_of_the_user_and_the_rest_behind()
    {
        var run = Make.Run(Make.Csv("a;b;c\n1;2;3"));
        Assert.Equal("c;a\r\n3;1\r\n", Text(new Output("x", new CsvFormat()) { Fields = ["c", "a"] }));
        Assert.Equal("c;a;b\r\n3;1;2\r\n", Text(new Output("x", new CsvFormat()) { Fields = ["c", "a"], AllOtherFields = true }));

        // a till that reads by position may want the price in two places
        Assert.Equal("1;2;2;3\r\n", Text(new Output("x", new CsvFormat { Header = false }) { Fields = ["a", "b", "b", "c"] }));
        Assert.Equal(OutputProblem.NameTwice, Assert.Throws<OutputException>(() => Text(new Output("x", new JsonFormat()) { Fields = ["a", "b", "b"] })).Problem);
        Assert.Equal(OutputProblem.NoFields, Assert.Throws<OutputException>(() => Text(new Output("x", new CsvFormat()))).Problem);

        TargetField[] fields = [Make.Field("a", required: true), Make.Field("b")];
        Assert.Equal("a", Assert.Single(OutputWriter.RequiredButLeftOut(new Output("x", new CsvFormat()) { Fields = ["b"] }, fields)).Id);

        string Text(Output output)
        {
            using var stream = new MemoryStream();
            OutputWriter.Write(stream, output, run.Fields, run.Rows());
            return Encoding.UTF8.GetString(stream.ToArray());
        }
    }

    [Theory]
    [InlineData("{lieferant}_{datum}", "Tannhof_2027-01-31.csv")]
    [InlineData("{datei}-{ZEIT}", "preise kw02-0815.csv")]
    [InlineData("{unbekannt}", "{unbekannt}.csv")]
    [InlineData("../../etc/{lieferant}", "_.._etc_Tannhof.csv")]
    [InlineData("  ", "export.csv")]
    [InlineData("con", "_con.csv")]
    public void File_names(string pattern, string expected) => Assert.Equal(expected, FileNames.Build(pattern, "preise kw02.xlsx", "Tannhof", new DateTime(2027, 1, 31, 8, 15, 0), ".csv"));

    [Theory]
    [InlineData("TT.MM.JJJJ hh:mm:ss", "31.01.2027 08:05:09")]
    [InlineData("JJMMTT", "270131")]
    [InlineData("Tag TT", "Tag 31")]
    [InlineData("JJJJ-MM-TTThh:mm:ssZ", "2027-01-31T08:05:09Z")]
    [InlineData("Komm vomTT.MM. hh:mmUhr", "Komm vom31.01. 08:05Uhr")]
    public void Date_patterns(string pattern, string expected) => Assert.Equal(expected, DatePattern.Write(new DateTime(2027, 1, 31, 8, 5, 9), pattern, withTime: false));
}
