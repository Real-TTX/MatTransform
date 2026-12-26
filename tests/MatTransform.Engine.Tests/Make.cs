using System.IO.Compression;
using System.Text;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;
using MatTransform.Engine.Writing;

namespace MatTransform.Engine.Tests;

/// <summary>Small files and short profiles for the tests.</summary>
internal static class Make
{
    static Make() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static Encoding Windows1252 => Encoding.GetEncoding(1252);

    public static SourceTable Csv(string text, ReadOptions? options = null, Encoding? encoding = null) => File((encoding ?? new UTF8Encoding(false)).GetBytes(text), "list.csv", options);

    public static SourceTable Json(string text, ReadOptions? options = null) => File(Encoding.UTF8.GetBytes(text), "list.json", options);

    public static SourceTable Xml(string text, ReadOptions? options = null) => File(Encoding.UTF8.GetBytes(text), "list.xml", options);

    public static SourceTable File(byte[] content, string name, ReadOptions? options = null) => SourceTable.Open(new MemoryStream(content), name, options);

    public static ReadProblem Fails(byte[] content, string name, ReadOptions? options = null) => Assert.Throws<ReadException>(() => File(content, name, options)).Problem;

    /// <summary>All rows as text, the cells divided by a bar.</summary>
    public static string[] Lines(this SourceTable table) => [.. table.Rows().Select(row => string.Join('|', row.Cells.Select(cell => cell.AsText())))];

    public static string[] Names(this SourceTable table) => [.. table.Columns.Select(column => column.Name)];

    public static TargetField Field(string id, FieldType type = FieldType.Text, bool required = false) => new(id, id, id, type) { Required = required };

    /// <summary>Fills one field from the column "v" and says what comes out.</summary>
    public static Outcome One(FieldType type, string cell, params Step[] steps) => One(Field("f", type), cell, steps);

    public static Outcome One(TargetField field, string cell, params Step[] steps) => One(field, Csv($"v;w\n{Quote(cell)};x"), steps);

    public static Outcome One(TargetField field, SourceTable table, params Step[] steps)
    {
        var run = new Transformation(table, [field], new Profile { Fields = [new FieldMapping(field.Id, "v") { Steps = steps }] });
        var row = run.Rows().First();
        return new Outcome(row.Values[0], row.Problems.Count == 0 ? null : row.Problems[0].Problem);
    }

    /// <summary>Every column becomes a text field of the same name, unless a field says something else.</summary>
    public static Transformation Run(SourceTable table, Profile? profile = null, RuleLibrary? library = null, params TargetField[] fields)
    {
        var all = fields.Length > 0 ? fields : [.. table.Columns.Select(column => Field(column.Name))];
        profile ??= new Profile();
        return new Transformation(table, all, profile.Fields.Count > 0 ? profile : profile with { Fields = [.. all.Where(field => table.IndexOf(field.Id) >= 0).Select(field => new FieldMapping(field.Id, field.Id))] }, library);
    }

    /// <summary>What the run has to say about its rows.</summary>
    public static ProblemCode[] Codes(this Transformation run) => [.. run.Check().Findings.Select(finding => finding.Code)];

    public static string[] Lines(this Transformation run) => [.. run.Rows().Select(row => string.Join('|', row.Values.Select(value => value.AsText())))];

    public static string Write(OutputFormat format, SourceTable table, params TargetField[] fields)
    {
        var run = Run(table, fields: fields);
        using var stream = new MemoryStream();
        OutputWriter.Write(stream, new Output("test", format) { AllOtherFields = true }, run.Fields, run.Rows());
        return Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n", StringComparison.Ordinal);
    }

    /// <summary>One sheet as a table.</summary>
    /// <param name="tail">XML behind the rows, for cells that are merged.</param>
    public static SourceTable Sheet(object?[][] rows, string tail = "") => File(Excel(tail, ("a", false, rows)), "list.xlsx");

    /// <summary>A workbook with the least Excel needs. Cells are texts, numbers, dates and yes or no; a <see cref="Coded"/> is a number with a format, a <see cref="Raw"/> anything else.</summary>
    public static byte[] Excel(params (string Name, bool Hidden, object?[][] Rows)[] sheets) => Excel(string.Empty, sheets);

    private static byte[] Excel(string tail, params (string Name, bool Hidden, object?[][] Rows)[] sheets)
    {
        var formats = sheets.SelectMany(sheet => sheet.Rows).SelectMany(row => row).OfType<Coded>().Select(cell => cell.Format).Distinct().ToList();
        const string main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        const string office = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Part("[Content_Types].xml", """<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/></Types>""");
            Part("_rels/.rels", $"""<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="r1" Type="{office}/officeDocument" Target="xl/workbook.xml"/></Relationships>""");
            Part("xl/workbook.xml", $"""<workbook xmlns="{main}" xmlns:r="{office}"><sheets>{string.Concat(sheets.Select((sheet, i) => $"""<sheet name="{sheet.Name}" sheetId="{i + 1}" {(sheet.Hidden ? "state=\"hidden\" " : "")}r:id="s{i + 1}"/>"""))}</sheets></workbook>""");
            Part("xl/_rels/workbook.xml.rels", $"""<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">{string.Concat(sheets.Select((_, i) => $"""<Relationship Id="s{i + 1}" Type="{office}/worksheet" Target="worksheets/sheet{i + 1}.xml"/>"""))}<Relationship Id="st" Type="{office}/styles" Target="styles.xml"/></Relationships>""");
            Part("xl/styles.xml", $"""<styleSheet xmlns="{main}"><numFmts count="{formats.Count}">{string.Concat(formats.Select((format, i) => $"""<numFmt numFmtId="{170 + i}" formatCode="{System.Security.SecurityElement.Escape(format)}"/>"""))}</numFmts><cellXfs count="{formats.Count + 2}"><xf numFmtId="0"/><xf numFmtId="14" applyNumberFormat="1"/>{string.Concat(formats.Select((_, i) => $"""<xf numFmtId="{170 + i}" applyNumberFormat="1"/>"""))}</cellXfs></styleSheet>""");
            for (var i = 0; i < sheets.Length; i++)
            {
                var rows = sheets[i].Rows.Select((cells, r) => $"""<row r="{r + 1}">{string.Concat(cells.Select((cell, c) => Cell(cell, $"{(char)('A' + c)}{r + 1}")))}</row>""");
                Part($"xl/worksheets/sheet{i + 1}.xml", $"""<worksheet xmlns="{main}"><sheetData>{string.Concat(rows)}</sheetData>{tail}</worksheet>""");
            }

            void Part(string name, string content)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                writer.Write("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""" + content);
            }
        }

        return stream.ToArray();

        string Cell(object? value, string at) => value switch
        {
            null => "",
            string text => $"""<c r="{at}" t="inlineStr"><is><t xml:space="preserve">{System.Security.SecurityElement.Escape(text)}</t></is></c>""",
            bool yes => $"""<c r="{at}" t="b"><v>{(yes ? 1 : 0)}</v></c>""",
            DateTime date => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"""<c r="{at}" s="1"><v>{date.ToOADate()}</v></c>"""),
            Coded coded => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"""<c r="{at}" s="{2 + formats.IndexOf(coded.Format)}"><v>{coded.Number}</v></c>"""),
            Raw raw => $"""<c r="{at}" {raw.Attributes}>{raw.Inside}</c>""",
            _ => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"""<c r="{at}"><v>{value}</v></c>"""),
        };
    }

    private static string Quote(string text) => $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

    public sealed record Coded(double Number, string Format = "00000");

    public sealed record Raw(string Attributes, string Inside);
}
