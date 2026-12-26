namespace MatTransform.Engine.Reading;

public enum FileKind
{
    /// <summary>CSV and TXT: one row per line, cells divided by a character.</summary>
    Delimited,

    /// <summary>XLS, XLSX and XLSB.</summary>
    Excel,
    Json,
    Xml,
}

public enum TextEncoding
{
    Utf8,
    Utf16,
    Utf16BigEndian,

    /// <summary>The Western European encoding of old Windows programs.</summary>
    Windows1252,
}

/// <summary>What the user has fixed about reading. Everything left out is recognised from the file.</summary>
public sealed record ReadOptions
{
    public static ReadOptions Automatic { get; } = new();

    public FileKind? Kind { get; init; }

    /// <summary>The sheet, or the path of the list in JSON and XML: <c>catalog/items</c>.</summary>
    public string? List { get; init; }

    /// <summary>The number of the row with the names of the columns, 0 when there is none.</summary>
    public int? HeaderRow { get; init; }

    /// <summary>With a comma set here, lines like <c>A1,Rohr,12,50</c> have four cells and are no longer held back as cut prices.</summary>
    public char? Delimiter { get; init; }

    public TextEncoding? Encoding { get; init; }
}
