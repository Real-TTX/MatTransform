using System.Text;
using MatTransform.Core.Documents;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Running;
using MatTransform.Engine.Writing;

namespace MatTransform.Core.Targets;

/// <summary>A CSV as a table: the names, whether a column holds numbers, and the rows.</summary>
public sealed record PreviewTable(IReadOnlyList<(string Name, bool Numbers)> Columns, IReadOnlyList<IReadOnlyList<string>> Rows);

/// <summary>What an output looks like with a few articles.</summary>
/// <param name="Text">The file itself, cut when a template makes it very long.</param>
/// <param name="Table">Only a CSV has one.</param>
public sealed record OutputPreview(string FileName, string Text, PreviewTable? Table);

/// <summary>Writes the file with a few articles, exactly as it is written later. So a template that does not work is noticed in the form and not at night.</summary>
public static class OutputTrial
{
    private const int LongestText = 20_000;
    public const string Supplier = "Lindvogel";
    public const string SourceFile = "lindvogel.xlsx";

    /// <exception cref="RuleException">The settings do not work.</exception>
    public static OutputPreview Run(Output output, IReadOnlyList<TargetField> fields, string language, DateTime now) => Run(output, fields, SampleRows.For(fields, language), SourceFile, Supplier, now);

    /// <summary>The same with real articles.</summary>
    /// <exception cref="RuleException">The settings do not work.</exception>
    public static OutputPreview Run(Output output, IReadOnlyList<TargetField> fields, IReadOnlyList<ResultRow> rows, string sourceFile, string supplier, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(output);
        var encoding = output.Format is CsvFormat { Encoding: OutputEncoding.Windows1252 } ? CodePagesEncodingProvider.Instance.GetEncoding(1252) : null;
        var text = (encoding ?? Encoding.UTF8).GetString(Write(output, fields, rows)).TrimStart('\uFEFF');
        return new OutputPreview(
            FileNames.Build(output.FileName, sourceFile, supplier, now, output.Format.FileEnding),
            CleanText.Cut(text, LongestText),
            output.Format is CsvFormat csv ? Table(output, csv, fields, rows) : null);
    }

    /// <summary>Whether the file can be written with these fields.</summary>
    public static bool Works(Output output, IReadOnlyList<TargetField> fields, string language)
    {
        ArgumentNullException.ThrowIfNull(output);
        try
        {
            Write(output, fields, SampleRows.For(fields, language));
            return true;
        }
        catch (RuleException)
        {
            return false;
        }
    }

    private static byte[] Write(Output output, IReadOnlyList<TargetField> fields, IReadOnlyList<ResultRow> rows)
    {
        using var file = new MemoryStream();
        try
        {
            OutputWriter.Write(file, output, fields, rows);
        }
        catch (OutputException ex)
        {
            throw Broken(output.Format, ex);
        }

        return file.ToArray();
    }

    /// <summary>The same cells in a file that is easy to take apart again. The encoding stays, so that a letter it does not know is replaced here too.</summary>
    private static PreviewTable Table(Output output, CsvFormat csv, IReadOnlyList<TargetField> fields, IReadOnlyList<ResultRow> rows)
    {
        var encoding = csv.Encoding == OutputEncoding.Windows1252 ? TextEncoding.Windows1252 : TextEncoding.Utf8;
        var plain = output with { Format = csv with { Delimiter = ";", Quotes = CsvQuotes.Always, Encoding = encoding == TextEncoding.Windows1252 ? csv.Encoding : OutputEncoding.Utf8, WindowsLineEnds = true, Header = true } };
        using var file = new MemoryStream(Write(plain, fields, rows));
        using var table = SourceTable.Open(file, SourceFile, new ReadOptions { Kind = FileKind.Delimited, Delimiter = ';', HeaderRow = 1, Encoding = encoding });
        var columns = output.Fields.Select(key => fields.First(field => field.Id == key)).Concat(output.AllOtherFields ? fields.Where(field => !output.Fields.Contains(field.Id)) : []);
        return new PreviewTable([.. columns.Select(field => (field.TechnicalName, FieldInput.HasLimits(field.Type)))], [.. table.Rows().Select(row => (IReadOnlyList<string>)[.. row.Cells.Select(cell => cell.AsText())])]);
    }

    private static RuleException Broken(OutputFormat format, OutputException ex)
    {
        var place = format is XmlFormat ? nameof(OutputInput.Xml) : nameof(OutputInput.Json);
        return (ex.Problem, ex.Detail) switch
        {
            (OutputProblem.TemplateInvalid, "DOCTYPE") => new RuleException("OutputProblem.TemplateInvalid.Entity", $"{place}.{nameof(JsonInput.Template)}"),
            (OutputProblem.TemplateInvalid, { } line) => new RuleException("OutputProblem.TemplateInvalid.Line", $"{place}.{nameof(JsonInput.Template)}", line.Split(' ')[^1]),
            (OutputProblem.TooDeep, _) when format is XmlFormat { Template: null } => new RuleException("OutputProblem." + ex.Problem, $"{place}.{nameof(XmlInput.Path)}"),
            (OutputProblem.TemplateInvalid or OutputProblem.TooDeep or OutputProblem.NoPlaceForRows, _) => new RuleException("OutputProblem." + ex.Problem, $"{place}.{nameof(JsonInput.Template)}"),
            (OutputProblem.PathMissing, _) => new RuleException("OutputProblem." + ex.Problem, format is XmlFormat ? $"{place}.{nameof(XmlInput.Place)}" : $"{place}.{nameof(JsonInput.Path)}", ex.Detail ?? ""),
            (OutputProblem.DatePatternInvalid, _) => new RuleException("OutputProblem." + ex.Problem, nameof(OutputInput.OwnDate), ex.Detail ?? ""),
            _ => new RuleException("OutputProblem." + ex.Problem, nameof(OutputInput.Fields), ex.Detail ?? ""),
        };
    }
}
