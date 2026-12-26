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
            return IsWorkbook(stream) ? FileKind.Excel : throw new ReadException(ReadProblem.UnknownKind, "ZIP");
        }

        // the oldest XLS files have no envelope and start with the record 9; some programs still write them
        if (start.StartsWith(OldExcel) || (ending == ".xls" && start is [0x09, 0x00 or 0x02 or 0x04 or 0x08, ..]))
        {
            return FileKind.Excel;
        }

        var encoding = TextDecoding.Examine(stream).Encoding;
        if (start.StartsWith("%PDF"u8) || (encoding is TextEncoding.Utf8 or TextEncoding.Windows1252 && start.Contains((byte)0)))
        {
            throw new ReadException(ReadProblem.UnknownKind);
        }

        // only the first element counts: a description may contain a whole web page
        var text = TextDecoding.Get(encoding).GetString(start).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        if (WebPage().IsMatch(text))
        {
            throw new ReadException(ReadProblem.UnknownKind, "HTML");
        }

        return ending switch
        {
            ".json" => FileKind.Json,
            ".xml" => FileKind.Xml,
            _ when text.StartsWith("<?xml", StringComparison.Ordinal) => FileKind.Xml,
            ".csv" or ".txt" or ".tsv" or ".tab" => Json().IsMatch(text) ? FileKind.Json : FileKind.Delimited,
            _ => text.Length == 0 ? FileKind.Delimited : text[0] switch
            {
                '{' or '[' => FileKind.Json,
                '<' => FileKind.Xml,
                _ => FileKind.Delimited,
            },
        };
    }

    /// <summary>A workbook of Excel is a ZIP file, but so is one of LibreOffice, and a zipped CSV too.</summary>
    private static bool IsWorkbook(Stream stream)
    {
        try
        {
            stream.Position = 0;
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            return zip.Entries.Any(entry => entry.FullName.EndsWith("workbook.xml", StringComparison.OrdinalIgnoreCase) || entry.FullName.EndsWith("workbook.bin", StringComparison.OrdinalIgnoreCase));
        }
        catch (InvalidDataException)
        {
            // damaged; reading it will say so
            return true;
        }
    }

    [GeneratedRegex(@"^(?:<\?xml[^>]*>|<!--.*?-->|<!doctype\s+(?!html)[^>]*>|\s+)*<(?:!doctype\s+html|html)\b", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex WebPage();

    /// <summary>A line of a list may well start with a bracket, but not with two of them or with a name in quotes behind one.</summary>
    [GeneratedRegex(@"^(?:\[\s*[\[{]|\{\s*"")", RegexOptions.CultureInvariant)]
    private static partial Regex Json();
}
