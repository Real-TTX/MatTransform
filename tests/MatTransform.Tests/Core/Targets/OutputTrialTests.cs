using System.Text.Json;
using System.Xml.Linq;
using MatTransform.Core.Seed;
using MatTransform.Core.Targets;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Writing;
using MatTransform.Tests.Support;

namespace MatTransform.Tests.Core.Targets;

/// <summary>The preview of an output is the file that the engine writes.</summary>
public sealed class OutputTrialTests
{
    private static readonly DateTime Now = new(2027, 1, 31, 8, 5, 0);
    private static readonly IReadOnlyList<TargetField> Fields;

    static OutputTrialTests()
    {
        AllTexts.Load();
        Fields = SampleTarget.Target("de").Fields.ForEngine();
    }

    [Fact]
    public void The_sample_has_27_fields_and_three_files_that_work_in_both_languages()
    {
        foreach (var language in Languages.All)
        {
            var target = SampleTarget.Target(language);
            Assert.Equal((27, 27, 27), (target.Fields.Rows.Count, target.Fields.Rows.Select(row => row.Field.Id).Distinct().Count(), target.Fields.Rows.Select(row => row.Field.Name).Distinct().Count()));
            Assert.Equal(31, target.Words.Rows.Count);
            Assert.All(target.Words.Rows.Where(row => row.Word is not null), row => Assert.NotNull(target.Fields.Find(row.Word!.FieldId)));
            var outputs = SampleTarget.Outputs(language, target);
            Assert.Equal([8, 7, 27], outputs.Select(output => output.Content.Fields.Count));
            Assert.All(outputs, output => Assert.NotEmpty(Try(output.Content, language).Text));
            Assert.DoesNotContain('[', string.Concat(SampleTarget.Rules(language, target).Select(rule => rule.Name)) + target.Name + string.Concat(target.Fields.Rows.Select(row => row.Field.Name + row.Description)));
        }
    }

    [Fact]
    public void A_CSV_is_shown_as_the_file_and_as_a_table()
    {
        var preview = Try(new Output("", new CsvFormat { Quotes = CsvQuotes.Text, Encoding = OutputEncoding.Windows1252 }) { Fields = ["name", "price_net", "pack_size"], FileName = "{lieferant}_{datum}" });
        Assert.Equal("Lindvogel_2027-01-31.csv", preview.FileName);
        Assert.Equal("\"name\";\"price_net\";\"pack_size\"\r\n\"Ordner A4 breit, blau\";2,49;10\r\n\"Regal \"\"Nova\"\"; weiß\";1249,00;1\r\n\"Büroklammern, 26 mm\";;50\r\n", preview.Text);
        Assert.Equal([("name", false), ("price_net", true), ("pack_size", true)], preview.Table!.Columns);
        Assert.Equal([["Ordner A4 breit, blau", "2,49", "10"], ["Regal \"Nova\"; weiß", "1249,00", "1"], ["Büroklammern, 26 mm", "", "50"]], preview.Table.Rows);
    }

    [Fact]
    public void The_table_shows_the_cells_whatever_the_file_looks_like()
    {
        var plain = Try(new Output("", new CsvFormat()) { Fields = ["name", "available"] }).Table!.Rows;
        var strange = Try(new Output("", new CsvFormat { Delimiter = "a", Header = false, Encoding = OutputEncoding.Utf8WithMark, WindowsLineEnds = false }) { Fields = ["name", "available"] });
        Assert.Equal(plain, strange.Table!.Rows);
        Assert.StartsWith("\"Ordner A4 breit, blau\"a1\n", strange.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void JSON_and_XML_are_the_file_that_the_engine_writes()
    {
        var json = Try(new Output("", new JsonFormat { Template = """{"shop":1,"items":[]}""", Path = "items" }) { Fields = ["sku", "price_net"] });
        Assert.Null(json.Table);
        var items = JsonDocument.Parse(json.Text).RootElement.GetProperty("items");
        Assert.Equal((3, 2.49m), (items.GetArrayLength(), items[0].GetProperty("price_net").GetDecimal()));

        var xml = XDocument.Parse(Try(new Output("", new XmlFormat { Path = "data/list", Element = "item" }) { Fields = ["sku", "price_net"] }).Text);
        Assert.Equal(3, xml.Root!.Element("list")!.Elements("item").Count());
    }

    [Fact]
    public void Limits_of_a_field_hold_for_the_invented_values_too()
    {
        TargetField[] fields = [new("a", "A", "price_net", FieldType.Money) { Minimum = 5, Maximum = 6, Required = true }, new("b", "B", "irgendwas", FieldType.Gtin) { Required = true }, new("c", "C", "sku", FieldType.Date) { Required = true }];
        var rows = OutputTrial.Run(new Output("", new CsvFormat()) { Fields = ["a", "b", "c"] }, fields, "de", Now).Table!.Rows;
        Assert.Equal(["5,00", "2000000000015", "2027-01-15"], rows[0]);
        Assert.Equal("6,00", rows[1][0]);
    }

    [Theory]
    [InlineData("""{"a":[}""", null, "OutputProblem.TemplateInvalid.Line", "Json.Template")]
    [InlineData("""{"a":1}""", null, "OutputProblem.NoPlaceForRows", "Json.Template")]
    [InlineData("""{"a":[]}""", "b", "OutputProblem.PathMissing", "Json.Path")]
    public void What_is_wrong_with_a_template_in_JSON_is_said_in_words(string template, string? path, string key, string field) =>
        Refused(new JsonFormat { Template = template, Path = path }, key, field);

    [Theory]
    [InlineData("<a><b></a>", null, "OutputProblem.TemplateInvalid.Line", "Xml.Template")]
    [InlineData("<!DOCTYPE a [<!ENTITY x \"y\">]><a><b/></a>", null, "OutputProblem.TemplateInvalid.Entity", "Xml.Template")]
    [InlineData("<a><b>1</b></a>", null, "OutputProblem.NoPlaceForRows", "Xml.Template")]
    [InlineData("<a><b/></a>", "a/c", "OutputProblem.PathMissing", "Xml.Place")]
    public void What_is_wrong_with_a_template_in_XML_is_said_in_words(string template, string? path, string key, string field) =>
        Refused(new XmlFormat { Template = template, Path = path }, key, field);

    [Fact]
    public void What_goes_too_deep_is_said_at_the_field_it_comes_from()
    {
        var deep = string.Concat(Enumerable.Repeat("<a>", 70)) + string.Concat(Enumerable.Repeat("</a>", 70));
        Refused(new XmlFormat { Template = deep }, "OutputProblem.TooDeep", "Xml.Template");
        Refused(new XmlFormat { Path = string.Concat(Enumerable.Repeat("a/", 70)) }, "OutputProblem.TooDeep", "Xml.Path");
        Refused(new JsonFormat { Template = """{"a":"\ud800","items":[]}""" }, "OutputProblem.TemplateInvalid", "Json.Template");
    }

    [Fact]
    public void Fields_and_dates_that_do_not_work_are_named()
    {
        TargetField[] twice = [new("a", "A", "x", FieldType.Text), new("b", "B", "x", FieldType.Text)];
        Assert.Equal("OutputProblem.NameTwice", Assert.Throws<RuleException>(() => OutputTrial.Run(new Output("", new JsonFormat()) { Fields = ["a", "b"] }, twice, "de", Now)).Key);
        Refused(new CsvFormat { DatePattern = "QQ" }, "OutputProblem.DatePatternInvalid", "OwnDate");
    }

    [Fact]
    public void A_very_long_file_is_cut()
    {
        var text = Try(new Output("", new JsonFormat { Template = $$"""{"note":"{{new string('x', 50_000)}}","items":[]}""" }) { Fields = ["sku"] }).Text;
        Assert.True(text.Length < 20_100 && text.EndsWith('…'), text[^20..]);
    }

    private static OutputPreview Try(Output output, string language = "de") => OutputTrial.Run(output, Fields, language, Now);

    private static void Refused(OutputFormat format, string key, string field)
    {
        var refused = Assert.Throws<RuleException>(() => Try(new Output("", format) { Fields = ["sku"] }));
        Assert.Equal((key, field), (refused.Key, refused.Field));
        Assert.All(Languages.All, language => Assert.DoesNotContain('{', TextCatalog.Get(language, refused.Key, [.. refused.Values])));
    }
}
