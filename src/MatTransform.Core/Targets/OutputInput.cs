using MatTransform.Core.Documents;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Writing;

namespace MatTransform.Core.Targets;

public enum OutputKind
{
    Csv,
    Json,
    Xml,
}

/// <summary>What stands between two cells of a CSV.</summary>
public enum Separator
{
    Semicolon,
    Comma,
    Tab,
    Bar,

    /// <summary>What the person has typed.</summary>
    Own,
}

public enum DateChoice
{
    /// <summary>2027-01-31</summary>
    Plain,

    /// <summary>31.01.2027</summary>
    German,

    /// <summary>31.01.2027 00:00:00</summary>
    GermanTime,

    /// <summary>What the person has typed.</summary>
    Own,
}

/// <summary>The form of an output, as it was typed. What belongs to another format than the chosen one is there and not looked at.</summary>
public sealed record OutputInput
{
    public string? Name { get; init; }
    public string? Description { get; init; }
    public string? FileName { get; init; } = new Output("", new CsvFormat()).FileName;
    public OutputKind Format { get; init; }
    public CsvInput Csv { get; init; } = new();
    public JsonInput Json { get; init; } = new();
    public XmlInput Xml { get; init; } = new();
    public DateChoice Date { get; init; }
    public string? OwnDate { get; init; }

    /// <summary>What a yes and a no are in a file that knows only text: CSV and XML.</summary>
    public string? Yes { get; init; } = "1";
    public string? No { get; init; } = "0";

    /// <summary>JSON and XML with line breaks and blanks in front.</summary>
    public bool Indented { get; init; } = true;

    /// <summary>The keys of the fields in their order.</summary>
    public IReadOnlyList<string> Fields { get; init; } = [];

    private static readonly (DateChoice Choice, string Pattern)[] Patterns = [(DateChoice.German, "TT.MM.JJJJ"), (DateChoice.GermanTime, "TT.MM.JJJJ hh:mm:ss")];

    /// <summary>Fills the form.</summary>
    public static OutputInput Of(TargetOutput output, IReadOnlyList<TargetField> fields)
    {
        ArgumentNullException.ThrowIfNull(output);
        var content = output.Content;
        var pattern = content.Format.DatePattern;
        var date = pattern is null ? DateChoice.Plain : Patterns.Where(known => known.Pattern == pattern).Select(known => known.Choice).FirstOrDefault(DateChoice.Own);
        var form = new OutputInput
        {
            Name = output.Name,
            Description = output.Description,
            FileName = content.FileName,
            Date = date,
            OwnDate = date == DateChoice.Own ? pattern : null,
            Fields = content.AllOtherFields ? [.. content.Fields, .. fields.Select(field => field.Id).Except(content.Fields)] : content.Fields,
        };
        return content.Format switch
        {
            CsvFormat csv => form with { Format = OutputKind.Csv, Csv = CsvInput.Of(csv), Yes = csv.Yes, No = csv.No },
            JsonFormat json => form with { Format = OutputKind.Json, Json = JsonInput.Of(json), Indented = json.Indented },
            XmlFormat xml => form with { Format = OutputKind.Xml, Xml = XmlInput.Of(xml), Indented = xml.Indented, Yes = xml.Yes, No = xml.No },
            _ => throw new NotSupportedException(content.Format.GetType().Name),
        };
    }

    /// <summary>Makes the output, apart from its name: that one belongs to the list.</summary>
    /// <exception cref="RuleException">Something is missing or does not fit.</exception>
    public Output Read(IReadOnlyList<TargetField> fields)
    {
        if (Fields.Count == 0)
        {
            throw new RuleException("Rule.NoFields", nameof(Fields));
        }

        if (Fields.Count > Limits.FieldsOfATarget || Fields.Any(key => fields.All(field => field.Id != key)))
        {
            throw new RuleException("OutputProblem.FieldMissing", nameof(Fields));
        }

        var output = new Output("", ReadFormat()) { Fields = Fields };
        return Typed.Line(FileName, Limits.Name, nameof(FileName)) is { } name ? output with { FileName = name } : output;
    }

    private OutputFormat ReadFormat()
    {
        var (yes, no) = (Typed.Line(Yes, Limits.Name, nameof(Yes)) ?? "", Typed.Line(No, Limits.Name, nameof(No)) ?? "");
        return Format switch
        {
            OutputKind.Csv => Csv.Read() with { DatePattern = ReadDate(), Yes = yes, No = no },
            OutputKind.Json => Json.Read() with { DatePattern = ReadDate(), Indented = Indented },
            _ => Xml.Read() with { DatePattern = ReadDate(), Indented = Indented, Yes = yes, No = no },
        };
    }

    private string? ReadDate()
    {
        if (Date != DateChoice.Own)
        {
            return Patterns.FirstOrDefault(known => known.Choice == Date).Pattern;
        }

        var pattern = Typed.Line(OwnDate, Limits.Name, nameof(OwnDate));
        return pattern is not null && DatePattern.IsValid(pattern) ? pattern : throw new RuleException("Rule.DatePattern", nameof(OwnDate)) { OnlyMissing = pattern is null };
    }
}
