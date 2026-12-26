using MatTransform.Core.Documents;
using MatTransform.Core.Targets;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Writing;
using MatTransform.Tests.Support;

namespace MatTransform.Tests.Core.Targets;

public sealed class OutputInputTests
{
    private static readonly TargetField[] Fields = [new("nr", "Nummer", "nr", FieldType.Text), new("ek", "Einkauf", "ek", FieldType.Money), new("ab", "Gültig ab", "ab", FieldType.Date)];
    private static readonly OutputInput Form = new() { Name = "Webshop", Fields = ["nr", "ek"] };

    [Fact]
    public void Every_format_goes_through_the_form_and_comes_back_as_it_was()
    {
        foreach (var format in Examples.Formats)
        {
            // what the form cannot say apart: no path is its usual one
            var stored = format is XmlFormat { Path: null } xml ? xml with { Path = "articles" } : format;
            var output = new Output("", stored) { Fields = ["ek", "nr"], FileName = "{datei}" };
            Assert.Equal(EngineJson.Write(output), EngineJson.Write(OutputInput.Of(new TargetOutput { Content = output }, Fields).Read(Fields)));
        }
    }

    [Fact]
    public void An_output_with_all_other_fields_shows_them()
    {
        var form = OutputInput.Of(new TargetOutput { Name = "Archiv", Description = "Alles", Content = new Output("Archiv", new CsvFormat()) { Fields = ["ek"], AllOtherFields = true } }, Fields);
        Assert.Equal(["ek", "nr", "ab"], form.Fields);
        Assert.Equal(("Archiv", "Alles"), (form.Name, form.Description));
    }

    [Theory]
    [InlineData(";", Separator.Semicolon)]
    [InlineData(",", Separator.Comma)]
    [InlineData("\t", Separator.Tab)]
    [InlineData("|", Separator.Bar)]
    [InlineData("||", Separator.Own)]
    [InlineData(" ", Separator.Own)]
    public void Each_separator_has_its_choice(string sign, Separator choice)
    {
        var form = OutputInput.Of(new TargetOutput { Content = new Output("", new CsvFormat { Delimiter = sign }) { Fields = ["nr"] } }, Fields);
        Assert.Equal((choice, choice == Separator.Own ? sign : null), (form.Csv.Separator, form.Csv.OwnSeparator));
        Assert.Equal(sign, Assert.IsType<CsvFormat>(form.Read(Fields).Format).Delimiter);
    }

    [Fact]
    public void An_empty_name_of_the_file_is_the_usual_one()
    {
        Assert.Equal("{lieferant}_{datum}", (Form with { FileName = " " }).Read(Fields).FileName);
        Assert.Equal("{lieferant}_{datum}", new OutputInput().FileName);
    }

    [Fact]
    public void What_does_not_fit_is_named_at_its_field()
    {
        Refused("Rule.NoFields", "Fields", Form with { Fields = [] });
        Refused("OutputProblem.FieldMissing", "Fields", Form with { Fields = ["nr", "weg"] });
        foreach (var separator in new[] { null, "", "\"", "\n", "a\"b" })
        {
            Refused("Rule.WhichCharacter", "Csv.OwnSeparator", Form with { Csv = new CsvInput { Separator = Separator.Own, OwnSeparator = separator } });
        }

        Refused("Rule.DatePattern", "OwnDate", Form with { Date = DateChoice.Own });
        Refused("Rule.DatePattern", "OwnDate", Form with { Date = DateChoice.Own, OwnDate = "TT.MM.YYYY" });
        Refused("Rule.TemplateMissing", "Json.Template", Form with { Format = OutputKind.Json, Json = new JsonInput { Within = true, Template = " " } });
        Refused("Rule.TemplateMissing", "Xml.Template", Form with { Format = OutputKind.Xml, Xml = new XmlInput { Within = true } });
        Refused("Rule.TooLong", "FileName", Form with { FileName = new string('x', 101) });
    }

    [Fact]
    public void What_belongs_to_another_format_is_not_looked_at()
    {
        var form = Form with { Csv = new CsvInput { Separator = Separator.Own }, Json = new JsonInput { Within = true }, Xml = new XmlInput { Within = true } };
        Refused("Rule.WhichCharacter", "Csv.OwnSeparator", form);
        Assert.IsType<CsvFormat>((form with { Csv = new CsvInput() }).Read(Fields).Format);
        Assert.IsType<JsonFormat>((form with { Format = OutputKind.Json, Json = new JsonInput() }).Read(Fields).Format);
    }

    private static void Refused(string key, string field, OutputInput form)
    {
        var refused = Assert.Throws<RuleException>(() => form.Read(Fields));
        Assert.Equal((key, field), (refused.Key, refused.Field));
    }
}
