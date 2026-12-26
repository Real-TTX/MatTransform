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
}

/// <summary>The file as a whole cannot be read. Wrong values in single rows never throw.</summary>
public sealed class ReadException(ReadProblem problem, string? detail = null, Exception? inner = null)
    : Exception(detail is null ? problem.ToString() : $"{problem}: {detail}", inner)
{
    public ReadProblem Problem { get; } = problem;

    public string? Detail { get; } = detail;

    /// <summary>The lists there are instead, for <see cref="ReadProblem.ListMissing"/> and <see cref="ReadProblem.TooWide"/>. Empty for the other problems.</summary>
    public IReadOnlyList<SourceList> Lists { get; init; } = [];
}
