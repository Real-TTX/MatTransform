using System.IO.Compression;
using System.Text.RegularExpressions;

namespace MatTransform.Engine.Reading;

/// <summary>What a file is. The content counts more than the ending: an old .xls is often a CSV or a web page in disguise, and a .csv the sign-in page of the shop it comes from.</summary>
public static partial class FileKinds
{
    private static readonly byte[] OldExcel = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];
    private static readonly byte[] Zip = [0x50, 0x4B, 0x03, 0x04];

    /// <exception cref="ReadException">The file is of no kind the engine reads.</exception>
    public static FileKind Detect(Stream stream, string fileName)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(fileName);
        stream.Position = 0;
        var buffer = new byte[4096];
        var read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        var start = buffer.AsSpan(0, read);
        var ending = Path.GetExtension(fileName).ToLowerInvariant();
        if (start.StartsWith(Zip))
        {
            return ZipHolds(stream) is { } other ? throw new ReadException(ReadProblem.UnknownKind, other.Length > 0 ? other : null) : FileKind.Excel;
        }

        // the oldest XLS files have no envelope and start with the record 9; some programs still write them
        if (start.StartsWith(OldExcel) || (ending == ".xls" && start is [0x09, 0x00 or 0x02 or 0x04 or 0x08, ..]))
        {
            return FileKind.Excel;
        }

        var encoding = TextDecoding.Examine(stream).Encoding;
        if (start.StartsWith("%PDF"u8))
        {
            throw new ReadException(ReadProblem.UnknownKind, "PDF");
        }

        if (encoding is TextEncoding.Utf8 or TextEncoding.Windows1252 && start.Contains((byte)0))
        {
            throw new ReadException(ReadProblem.UnknownKind);
        }

        // only the first element counts: a description may contain a whole web page
        var text = TextDecoding.Get(encoding).GetString(start).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        if (WebPage().IsMatch(text))
        {
            throw new ReadException(ReadProblem.UnknownKind, "HTML");
        }

        // a table with cells that leave out the empty ones; read as XML the prices would stand in the wrong columns
        if (OldXmlSheet().IsMatch(text))
        {
            throw new ReadException(ReadProblem.UnknownKind, "Excel 2003 XML");
        }

        FileKind? byStart = text.Length == 0 ? null : text[0] switch
        {
            '{' or '[' => FileKind.Json,
            '<' => FileKind.Xml,
            _ => null,
        };
        return ending switch
        {
            ".json" => byStart ?? FileKind.Json,
            ".xml" => byStart ?? FileKind.Xml,
            _ when text.StartsWith("<?xml", StringComparison.Ordinal) => FileKind.Xml,
            ".csv" or ".txt" or ".tsv" or ".tab" => Json().IsMatch(text) ? FileKind.Json : IsOneElement(stream, text, encoding) ? FileKind.Xml : FileKind.Delimited,
            _ => byStart ?? FileKind.Delimited,
        };
    }

    /// <summary>XML without its first line. A header may have tags too, but nothing closes them at the end of the file: &lt;b>Nr&lt;/b>;Preis.</summary>
    private static bool IsOneElement(Stream stream, string start, TextEncoding encoding)
    {
        if (FirstElement().Match(start) is not { Success: true } first)
        {
            return false;
        }

        stream.Position = Math.Max(0, (stream.Length - 200) & ~1);
        var buffer = new byte[202];
        var end = TextDecoding.Get(encoding).GetString(buffer, 0, stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false));
        return end.TrimEnd().EndsWith($"</{first.Groups[1].Value}>", StringComparison.Ordinal);
    }

    /// <summary>A workbook of Excel is a ZIP file, but so is one of LibreOffice, a letter of Word, and a zipped CSV too.</summary>
    /// <returns>What it is instead of a workbook of Excel, empty when that has no name here. Nothing for a workbook.</returns>
    private static string? ZipHolds(Stream stream)
    {
        try
        {
            stream.Position = 0;
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            return zip.Entries.Any(entry => entry.FullName.EndsWith("workbook.xml", StringComparison.OrdinalIgnoreCase) || entry.FullName.EndsWith("workbook.bin", StringComparison.OrdinalIgnoreCase)) ? null
                : zip.GetEntry("mimetype") is not null && zip.GetEntry("content.xml") is not null ? "OpenDocument"
                : zip.GetEntry("[Content_Types].xml") is not null ? ""
                : "ZIP";
        }
        catch (InvalidDataException)
        {
            return null; // damaged; reading it will say so
        }
    }

    // what was passed once is never looked at again, "(?>": else a file with many blank lines on top would take minutes
    [GeneratedRegex(@"^(?>(?:<\?xml[^>]*>|<!--.*?-->|<!doctype\s+(?!\s|html)[^>]*>|\s+)*)<(?:!doctype\s+html|html)\b", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex WebPage();

    [GeneratedRegex(@"^(?>(?:<\?.*?\?>|<!--.*?-->|\s+)*)<(?:\w+:)?Workbook\s[^>]*urn:schemas-microsoft-com:office:spreadsheet", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex OldXmlSheet();

    [GeneratedRegex(@"^(?>(?:<!--.*?-->|\s+)*)<([\w:.-]+)[\s>]", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex FirstElement();

    /// <summary>A line of a list may well start with a bracket, but not with two of them or with a name in quotes behind one.</summary>
    [GeneratedRegex(@"^(?:\[\s*[\[{]|\{\s*"")", RegexOptions.CultureInvariant)]
    private static partial Regex Json();
}
