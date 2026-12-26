using System.ComponentModel.DataAnnotations;
using MatTransform.Engine.Writing;

namespace MatTransform.Core.Targets;

/// <summary>What only a CSV asks for.</summary>
public sealed record CsvInput
{
    private const int LongestSeparator = 10;

    private static readonly (Separator Choice, string Sign)[] Signs = [(Separator.Semicolon, ";"), (Separator.Comma, ","), (Separator.Tab, "\t"), (Separator.Bar, "|")];

    public Separator Separator { get; init; }

    /// <summary>May be a blank, and a form would make nothing of it.</summary>
    [DisplayFormat(ConvertEmptyStringToNull = false)]
    public string? OwnSeparator { get; init; }

    /// <summary>12.50 instead of 12,50.</summary>
    public bool Point { get; init; }
    public CsvQuotes Quotes { get; init; }
    public OutputEncoding Encoding { get; init; }

    /// <summary>One character at the end of a line instead of two.</summary>
    public bool Linux { get; init; }
    public bool Header { get; init; } = true;
    public bool GuardFormulas { get; init; } = true;

    internal static CsvInput Of(CsvFormat csv)
    {
        var separator = Signs.Where(known => known.Sign == csv.Delimiter).Select(known => known.Choice).FirstOrDefault(Separator.Own);
        return new CsvInput
        {
            Separator = separator,
            OwnSeparator = separator == Separator.Own ? csv.Delimiter : null,
            Point = csv.DecimalSign == '.',
            Quotes = csv.Quotes,
            Encoding = csv.Encoding,
            Linux = !csv.WindowsLineEnds,
            Header = csv.Header,
            GuardFormulas = csv.GuardFormulas,
        };
    }

    internal CsvFormat Read() => new()
    {
        Delimiter = Separator == Separator.Own ? ReadOwn() : Signs.First(known => known.Choice == Separator).Sign,
        DecimalSign = Point ? '.' : ',',
        Quotes = Quotes,
        Encoding = Encoding,
        WindowsLineEnds = !Linux,
        Header = Header,
        GuardFormulas = GuardFormulas,
    };

    /// <summary>A quotation mark or the end of a line already means something else.</summary>
    private string ReadOwn()
    {
        const string field = $"{nameof(OutputInput.Csv)}.{nameof(OwnSeparator)}";
        var own = Typed.Exactly(OwnSeparator, field, LongestSeparator);
        return own.Length > 0 && !own.AsSpan().ContainsAny('"', '\n', '\r') ? own : throw new RuleException("Rule.WhichCharacter", field) { OnlyMissing = own.Length == 0 };
    }
}

/// <summary>What only JSON asks for.</summary>
public sealed record JsonInput
{
    /// <summary>The articles stand in a template of the person.</summary>
    public bool Within { get; init; }
    public string? Template { get; init; }
    public string? Path { get; init; }
    public EmptyFields Empty { get; init; }

    /// <summary>Every letter beyond the English ones as \uXXXX.</summary>
    public bool Ascii { get; init; }
    public bool Mark { get; init; }

    internal static JsonInput Of(JsonFormat json) => new()
    {
        Within = !string.IsNullOrWhiteSpace(json.Template),
        Template = json.Template,
        Path = json.Path,
        Empty = json.EmptyFields,
        Ascii = json.AsciiOnly,
        Mark = json.WithMark,
    };

    internal JsonFormat Read() => new()
    {
        Template = Within ? FormatInput.ReadTemplate(Template, $"{nameof(OutputInput.Json)}.{nameof(Template)}") : null,
        Path = Within ? Typed.Line(Path, Limits.Name, $"{nameof(OutputInput.Json)}.{nameof(Path)}") : null,
        EmptyFields = Empty,
        AsciiOnly = Ascii,
        WithMark = Mark,
    };
}

/// <summary>What only XML asks for.</summary>
public sealed record XmlInput
{
    private const string UsualPath = "articles";

    /// <summary>The element around each article.</summary>
    public string? Element { get; init; } = new XmlFormat().Element;

    /// <summary>The articles stand in a template of the person.</summary>
    public bool Within { get; init; }

    /// <summary>The elements around all articles.</summary>
    public string? Path { get; init; } = UsualPath;
    public string? Template { get; init; }

    /// <summary>The place in the template.</summary>
    public string? Place { get; init; }
    public EmptyFields Empty { get; init; }

    internal static XmlInput Of(XmlFormat xml)
    {
        var within = !string.IsNullOrWhiteSpace(xml.Template);
        return new XmlInput
        {
            Element = xml.Element,
            Within = within,
            Path = within ? UsualPath : xml.Path ?? UsualPath,
            Template = xml.Template,
            Place = within ? xml.Path : null,
            Empty = xml.EmptyFields,
        };
    }

    internal XmlFormat Read()
    {
        var format = new XmlFormat
        {
            Template = Within ? FormatInput.ReadTemplate(Template, $"{nameof(OutputInput.Xml)}.{nameof(Template)}") : null,
            Path = Within ? Typed.Line(Place, Limits.Name, $"{nameof(OutputInput.Xml)}.{nameof(Place)}") : Typed.Line(Path, Limits.Name, $"{nameof(OutputInput.Xml)}.{nameof(Path)}"),
            EmptyFields = Empty,
        };
        return Typed.Line(Element, Limits.Name, $"{nameof(OutputInput.Xml)}.{nameof(Element)}") is { } element ? format with { Element = element } : format;
    }
}

internal static class FormatInput
{
    /// <exception cref="RuleException">There is none, or it is too long.</exception>
    public static string ReadTemplate(string? typed, string field) => Typed.Lines(typed, Limits.Template, field) ?? throw new RuleException("Rule.TemplateMissing", field) { OnlyMissing = true };
}
