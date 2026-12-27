namespace MatTransform.Engine.Reading;

public enum ReadProblem
{
    /// <summary>Nothing in the file, or nothing but blanks.</summary>
    Empty,

    /// <summary>None of the kinds the engine reads: a PDF, a picture, a web page, a ZIP file.</summary>
    UnknownKind,

    /// <summary>The file says it is JSON, XML or Excel but cannot be read as such.</summary>
    Damaged,
    PasswordProtected,

    /// <summary>The chosen sheet or list is not in the file.</summary>
    ListMissing,

    /// <summary>The chosen header row is behind the end of the file.</summary>
    HeaderRowMissing,

    /// <summary>More than 16,384 columns. Most likely another list in the file is the right one.</summary>
    TooWide,

    /// <summary>More cells than whoever opens the file wants to have.</summary>
    TooManyCells,
}

/// <summary>The file as a whole cannot be read. Wrong values in single rows never throw.</summary>
public sealed class ReadException(ReadProblem problem, string? detail = null, Exception? inner = null)
    : Exception(detail is null ? problem.ToString() : $"{problem}: {detail}", inner)
{
    public ReadProblem Problem { get; } = problem;

    /// <summary>For <see cref="ReadProblem.UnknownKind"/> what the file is, when that is known: <c>PDF</c>, <c>ZIP</c>, <c>HTML</c>, <c>OpenDocument</c>, <c>Excel 2003 XML</c>.</summary>
    public string? Detail { get; } = detail;

    /// <summary>The line at which a damaged JSON or XML stops making sense, when it is known.</summary>
    public long? Line { get; init; }

    /// <summary>The lists there are instead, for <see cref="ReadProblem.ListMissing"/> and <see cref="ReadProblem.TooWide"/>. Empty for the other problems.</summary>
    public IReadOnlyList<SourceList> Lists { get; init; } = [];
}
