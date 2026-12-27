using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using MatTransform.Core.Accounts;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Rights;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Writing;
using MatTransform.Tests.Services.Targets;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Tests.Services.Deliveries;

/// <summary>What stands in the files that go out, byte by byte.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class WrittenFileTests(SampleApp app) : IClassFixture<SampleApp>
{
    private const string Head = "sku;name;gtin;price;weight;pack;since;active\r\n";

    [DbFact]
    public async Task A_table_for_Excel_has_commas_quotes_and_no_formula()
    {
        var (text, files) = await WriteAsync(new CsvFormat { GuardFormulas = true });
        Assert.Equal(Head
            + "10001;\"'=HYPERLINK(\"\"http://example.com\"\")\";4006381333931;12,50;-1,25;10;2027-01-31;1\r\n"
            + "10002;\"Säge; \"\"Groß\"\"\nmit Koffer\";;1249,00;;1;;0\r\n"
            + "010003;Hammer <A&B> 'x';4006381333931;0,10;1000,125;12;2027-02-01;1\r\n"
            + "10005;'-cmd|x;;-3,20;-7;2;;\r\n"
            + "10006;+49 30 1234;;99,00;;1000;2028-02-29;0\r\n", text[0]);
        Assert.Equal((5, 2, null), (files[0].Rows, files[0].Guarded, files[0].ChangedCharacters));
    }

    [DbFact]
    public async Task A_table_for_an_old_program_has_its_letters_signs_and_line_ends()
    {
        var format = new CsvFormat { Delimiter = "\t", Header = false, DecimalSign = '.', Quotes = CsvQuotes.Text, Encoding = OutputEncoding.Windows1252, WindowsLineEnds = false, Yes = "Y", No = "N", DatePattern = "TT.MM.JJJJ" };
        var person = await PersonAsync();
        var saved = await app.PutOutAsync(person, await app.TargetAsync(format), "Pellin " + person.Id, PutOut.List.Replace("Hammer", "Hammer ☂", StringComparison.Ordinal));
        var file = (await app.ResultAsync(person, saved.Delivery!.Value)).Files[0];
        var bytes = await app.DownloadAsync(person, saved.Delivery.Value, file);
        Assert.Equal(TextOf("\"10001\"\t\"=HYPERLINK(\"\"http://example.com\"\")\"\t\"4006381333931\"\t12.50\t-1.25\t10\t31.01.2027\tY\n"
            + "\"10002\"\t\"Säge; \"\"Groß\"\"\nmit Koffer\"\t\"\"\t1249.00\t\t1\t\tN\n"
            + "\"010003\"\t\"Hammer ? <A&B> 'x'\"\t\"4006381333931\"\t0.10\t1000.125\t12\t01.02.2027\tY\n"
            + "\"10005\"\t\"-cmd|x\"\t\"\"\t-3.20\t-7\t2\t\t\n"
            + "\"10006\"\t\"+49 30 1234\"\t\"\"\t99.00\t\t1000\t29.02.2028\tN\n"), TextOf(bytes));
        Assert.Contains((byte)0xE4, bytes); // one byte for the letter
        Assert.Equal(("☂", 0), (file.ChangedCharacters, file.Guarded));

        static string TextOf(object value) => value as string ?? Encoding.Latin1.GetString((byte[])value);
    }

    [DbFact]
    public async Task Json_has_numbers_and_no_field_without_a_value()
    {
        var (text, _) = await WriteAsync(new JsonFormat { Indented = false });
        using var json = JsonDocument.Parse(text[0]);
        var rows = json.RootElement.EnumerateArray().ToList();
        Assert.Equal("""{"sku":"10002","name":"Säge; \"Groß\"\nmit Koffer","price":1249.00,"pack":1,"active":false}""", rows[1].GetRawText());
        Assert.Equal(["10001", "10002", "010003", "10005", "10006"], rows.Select(row => row.GetProperty("sku").GetString()));
        Assert.Equal("=HYPERLINK(\"http://example.com\")", rows[0].GetProperty("name").GetString());
        Assert.Equal(("-1.25", "4006381333931", "2027-01-31"), (rows[0].GetProperty("weight").GetRawText(), rows[0].GetProperty("gtin").GetString(), rows[0].GetProperty("since").GetString()));
        Assert.Equal("-3.20", rows[3].GetProperty("price").GetRawText());
    }

    [DbFact]
    public async Task Xml_keeps_signs_and_line_breaks()
    {
        var (text, _) = await WriteAsync(new XmlFormat { Path = "catalog/articles", EmptyFields = EmptyFields.Empty, Yes = "true", No = "false" });
        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>", text[0], StringComparison.Ordinal);
        var rows = XDocument.Parse(text[0], LoadOptions.PreserveWhitespace).Root!.Element("articles")!.Elements("article").ToList();
        Assert.Equal(5, rows.Count);
        Assert.Equal("Hammer <A&B> 'x'", rows[2].Element("name")!.Value);
        Assert.Contains("Hammer &lt;A&amp;B&gt; 'x'", text[0], StringComparison.Ordinal);
        Assert.Equal("Säge; \"Groß\"\nmit Koffer", rows[1].Element("name")!.Value);
        Assert.Equal(["10002", "1249.00", "", "", "false"], new[] { "sku", "price", "gtin", "since", "active" }.Select(name => rows[1].Element(name)!.Value));
    }

    [DbFact]
    public async Task What_has_an_error_stands_in_a_table_of_its_own_with_the_reason_and_what_the_list_said()
    {
        var (text, files) = await WriteAsync(new CsvFormat(), new JsonFormat(), new XmlFormat());
        Assert.All(text.Take(3), one => Assert.DoesNotContain("10004", one, StringComparison.Ordinal));
        Assert.Equal((4, OutputFileKind.HeldBack, 1), (files.Count, files[3].Kind, files[3].Rows));
        Assert.Equal("\uFEFFZeile;Grund;sku;name;gtin;price;weight;pack;since;active\r\n5;Preis netto: „auf Anfrage“ ist keine Zahl;10004;'=Zange;;auf Anfrage;0,5;1;;ja\r\n", text[3]);
    }

    [DbFact]
    public async Task The_files_are_exactly_what_the_engine_writes_and_all_rows_are_accounted_for()
    {
        OutputFormat[] formats = [new CsvFormat { GuardFormulas = true }, new JsonFormat { AsciiOnly = true }, new XmlFormat { EmptyFields = EmptyFields.EmptyText }];
        var person = await PersonAsync();
        var saved = await app.PutOutAsync(person, await app.TargetAsync(formats), "Tannhof " + person.Id);
        var result = await app.ResultAsync(person, saved.Delivery!.Value);
        var run = result.Written!;
        Assert.Equal((6, 5, 1, 0), (run.Read, run.Good, run.HeldBack, run.Dropped));
        Assert.Equal([$"Tannhof {person.Id}-A.csv", $"Tannhof {person.Id}-B.json", $"Tannhof {person.Id}-C.xml"], result.Files.Take(3).Select(file => file.FileName));
        Assert.Matches($"^Tannhof {person.Id} [0-9]{{4}}-[0-9]{{2}}-[0-9]{{2}} Zeilen mit Fehler\\.csv$", result.Files[3].FileName);

        using var table = SourceTable.Open(new MemoryStream(Encoding.UTF8.GetBytes(PutOut.List)), "Tannhof.csv", run.Input.Profile.Reading);
        foreach (var (output, file) in run.Input.Outputs.Zip(result.Files))
        {
            using var expected = new MemoryStream();
            OutputWriter.Write(expected, output.Output, run.Input.Fields, run.Input.On(table).Rows());
            var written = await app.DownloadAsync(person, saved.Delivery.Value, file);
            Assert.Equal(expected.ToArray(), written);
            Assert.Equal(((long)written.Length, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(written))), (file.Size, file.Sha256));
        }
    }

    [DbFact]
    public async Task Without_an_error_there_is_no_table_for_it()
    {
        var person = await PersonAsync();
        var saved = await app.PutOutAsync(person, await app.TargetAsync(new CsvFormat()), "Lindvogel " + person.Id, "sku;price\n1;2,00\n");
        var file = Assert.Single((await app.ResultAsync(person, saved.Delivery!.Value)).Files);
        Assert.Equal(Head + "1;;;2,00;;;;\r\n", Encoding.UTF8.GetString(await app.DownloadAsync(person, saved.Delivery.Value, file)));
    }

    private async Task<(IReadOnlyList<string> Text, IReadOnlyList<OutputFile> Files)> WriteAsync(params OutputFormat[] formats)
    {
        var person = await PersonAsync();
        var saved = await app.PutOutAsync(person, await app.TargetAsync(formats), "Falkner " + person.Id);
        var files = (await app.ResultAsync(person, saved.Delivery!.Value)).Files;
        var text = new List<string>();
        foreach (var file in files)
        {
            text.Add(Encoding.UTF8.GetString(await app.DownloadAsync(person, saved.Delivery.Value, file)));
        }

        return (text, files);
    }

    private Task<Person> PersonAsync() => app.AddPersonAsync("Writer" + Guid.NewGuid().ToString("N")[..8], AppRole.Editor);
}
