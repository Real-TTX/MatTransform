using System.Globalization;
using MatTransform.Engine.Reading;

namespace MatTransform.Core.Deliveries;

/// <summary>Why a file cannot be read. The names are stored; each has a heading <c>FileTrouble.&lt;name&gt;</c> and a way out <c>FileTrouble.&lt;name&gt;.Do</c>.</summary>
public enum FileTrouble
{
    Empty,
    NoRows,
    NoList,
    Pdf,
    Zip,
    WebPage,
    OldExcelXml,
    OpenDocument,
    Damaged,
    DamagedAt,
    Password,
    TooWide,
    JsonTooLarge,
    PackedTooTightly,
    TooManyCells,
    TooSlow,
    TooLargeForServer,

    /// <summary>Somebody has set another kind than the file has. Nothing is wrong with the file.</summary>
    OtherKind,

    /// <summary>The disk is full. Nothing is wrong with the file.</summary>
    DiskFull,
}

/// <param name="Values">What goes into the places of the heading.</param>
public sealed record DeliveryReason(FileTrouble Trouble, params IReadOnlyList<string> Values)
{
    public static DeliveryReason Of(ReadException error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error.Problem switch
        {
            ReadProblem.Empty => new(FileTrouble.Empty),
            ReadProblem.PasswordProtected => new(FileTrouble.Password),
            ReadProblem.TooWide => new(FileTrouble.TooWide),
            ReadProblem.TooManyCells => new(FileTrouble.TooManyCells),
            ReadProblem.Damaged => error.Line is { } line ? new(FileTrouble.DamagedAt, line.ToString(CultureInfo.InvariantCulture)) : new(FileTrouble.Damaged),
            _ => new(error.Detail switch
            {
                "PDF" => FileTrouble.Pdf,
                "ZIP" => FileTrouble.Zip,
                "HTML" => FileTrouble.WebPage,
                "Excel 2003 XML" => FileTrouble.OldExcelXml,
                "OpenDocument" => FileTrouble.OpenDocument,
                _ => FileTrouble.NoList,
            }),
        };
    }

    /// <summary>What is wrong, in a few words.</summary>
    public string Heading(string language) => TextCatalog.Get(language, "FileTrouble." + Trouble, [.. Values]);

    /// <summary>What to do about it.</summary>
    public string WayOut(string language) => TextCatalog.Get(language, $"FileTrouble.{Trouble}.Do");
}
