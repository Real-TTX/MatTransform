using System.Text.Json.Serialization;

namespace MatTransform.Engine.Writing;

/// <summary>A file the user wants to get: which fields, in which order and in which format.</summary>
/// <param name="Name">What the user calls it.</param>
/// <param name="Format">CSV, JSON or XML with its settings.</param>
public sealed record Output(string Name, OutputFormat Format)
{
    /// <summary>The ids of the fields in the order in which they are written. In a CSV the same one may stand in two places.</summary>
    public IReadOnlyList<string> Fields { get; init; } = [];

    /// <summary>All fields that are not listed follow behind.</summary>
    public bool AllOtherFields { get; init; }

    /// <summary>The name without the ending. {datei}, {lieferant}, {datum} and {zeit} are filled in.</summary>
    public string FileName { get; init; } = "{lieferant}_{datum}";
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "format")]
[JsonDerivedType(typeof(CsvFormat), "csv")]
[JsonDerivedType(typeof(JsonFormat), "json")]
[JsonDerivedType(typeof(XmlFormat), "xml")]
public abstract record OutputFormat
{
    /// <summary>How dates are written, with TT, MM, JJJJ, JJ, hh, mm and ss, see <see cref="Writing.DatePattern"/>. Null for 2027-01-31, with the time behind a T when the field has one.</summary>
    public string? DatePattern { get; init; }

    [JsonIgnore]
    public abstract string FileEnding { get; }
}

public enum CsvQuotes
{
    WhenNeeded,

    /// <summary>Around the names and all fields of the type text and EAN.</summary>
    Text,
    Always,
}

public enum OutputEncoding
{
    Utf8,

    /// <summary>With the mark at the start that Excel needs to show umlauts.</summary>
    Utf8WithMark,
    Windows1252,
}

public sealed record CsvFormat : OutputFormat
{
    /// <summary>One character or several.</summary>
    public string Delimiter { get; init; } = ";";

    public bool Header { get; init; } = true;

    public char DecimalSign { get; init; } = ',';

    public CsvQuotes Quotes { get; init; }

    public OutputEncoding Encoding { get; init; }

    /// <summary>Windows ends a line with two characters, Linux with one.</summary>
    public bool WindowsLineEnds { get; init; } = true;

    public string Yes { get; init; } = "1";

    public string No { get; init; } = "0";

    /// <summary>
    /// A ' in front of a text that Excel would run as a formula, =HYPERLINK(…) for example. Off here, because not every program that reads the file takes the ' away again.
    /// </summary>
    public bool GuardFormulas { get; init; }

    public override string FileEnding => ".csv";
}

public enum EmptyFields
{
    LeaveOut,

    /// <summary>null in JSON, an empty element in XML.</summary>
    Empty,

    /// <summary>An empty text.</summary>
    EmptyText,

    /// <summary>0 for numbers, no for yes and no, an empty text for the rest.</summary>
    ZeroOrEmptyText,
}

public sealed record JsonFormat : OutputFormat
{
    /// <summary>JSON around the rows. Null or blank for the bare list.</summary>
    public string? Template { get; init; }

    /// <summary>Where in the template the rows go: <c>data/items</c>, an empty list or null. Null for the first empty list. Means nothing without a template.</summary>
    public string? Path { get; init; }

    public EmptyFields EmptyFields { get; init; }

    /// <summary>\u00e4 instead of ä.</summary>
    public bool AsciiOnly { get; init; }

    public bool Indented { get; init; } = true;

    public bool WithMark { get; init; }

    public override string FileEnding => ".json";
}

public sealed record XmlFormat : OutputFormat
{
    /// <summary>The element for each row.</summary>
    public string Element { get; init; } = "article";

    /// <summary>Without a template the elements around the rows: <c>catalog/articles</c>. With one the place in it, where the rows follow what is already there; null for the first empty element.</summary>
    public string? Path { get; init; }

    /// <summary>XML around the rows. Null or blank for none.</summary>
    public string? Template { get; init; }

    public EmptyFields EmptyFields { get; init; }

    public bool Indented { get; init; } = true;

    public string Yes { get; init; } = "1";

    public string No { get; init; } = "0";

    public override string FileEnding => ".xml";
}

public enum OutputProblem
{
    /// <summary>The template is no valid JSON or XML, has the same name twice in one JSON object or defines entities of its own.</summary>
    TemplateInvalid,

    /// <summary>The template or the path has more elements inside each other than anybody needs.</summary>
    TooDeep,

    /// <summary>The path does not lead anywhere in the template.</summary>
    PathMissing,

    /// <summary>The template has no empty list and no empty element for the rows, or something else stands where the path leads.</summary>
    NoPlaceForRows,

    /// <summary>The output has no fields.</summary>
    NoFields,

    /// <summary>The output lists a field that the target has not any more. Going on without it would leave the shop without the price.</summary>
    FieldMissing,

    /// <summary>A field has no technical name, and JSON and XML need one.</summary>
    NameEmpty,

    /// <summary>Two fields have the same technical name, or XML makes the same one of both. Who reads the file would see only one of them.</summary>
    NameTwice,

    /// <summary>The pattern for dates has letters that mean nothing here, YYYY or MMMM for example, or minutes without hours.</summary>
    DatePatternInvalid,
}

/// <summary>The settings of the output do not work. Thrown before the first byte is written.</summary>
public sealed class OutputException(OutputProblem problem, string? detail = null, Exception? inner = null) : Exception(detail is null ? problem.ToString() : $"{problem}: {detail}", inner)
{
    public OutputProblem Problem { get; } = problem;

    /// <summary>The field, the name or the pattern it is about.</summary>
    public string? Detail { get; } = detail;
}
