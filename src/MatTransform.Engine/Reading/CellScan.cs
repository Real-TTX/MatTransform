using System.Globalization;
using System.IO.Compression;
using System.Xml;

namespace MatTransform.Engine.Reading;

/// <summary>
/// Finds the cells of an XLSX file that the reader for Excel takes for something else, and a price list would go out wrong without a word: formulas that no program has calculated yet
/// and errors it does not know are empty cells to it, and a 12,50 that a program has written as a number is 1250.
/// </summary>
internal static class CellScan
{
    /// <summary>More than the longest thing <see cref="IsWorthReading"/> looks for.</summary>
    private const int Tail = 40;

    private static readonly Dictionary<(int Row, int Column), string> None = [];

    /// <returns>What the cells hold instead, by row and column, both counted from zero: the formula with its equals sign, or the text of the error.</returns>
    public static IReadOnlyDictionary<(int Row, int Column), string> Find(Stream stream, string sheet)
    {
        stream.Position = 0;
        Span<byte> start = stackalloc byte[2];
        if (stream.ReadAtLeast(start, 2, throwOnEndOfStream: false) < 2 || !start.SequenceEqual("PK"u8))
        {
            return None;
        }

        try
        {
            stream.Position = 0;
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            return Part(zip, sheet) is { } part && IsWorthReading(part) ? Read(part) : None;
        }
        catch (Exception e) when (e is InvalidDataException or XmlException)
        {
            // the sheet itself was read without trouble, so this is no reason to refuse it
            return None;
        }
    }

    private static ZipArchiveEntry? Part(ZipArchive zip, string sheet)
    {
        string? id = null, target = null;
        foreach (var element in Elements(zip.GetEntry("xl/workbook.xml"), "sheet"))
        {
            if (element.GetAttribute("name") == sheet)
            {
                id = element.GetAttribute("id", "http://schemas.openxmlformats.org/officeDocument/2006/relationships") ?? element.GetAttribute("id", "http://purl.oclc.org/ooxml/officeDocument/relationships");
                break;
            }
        }

        foreach (var element in Elements(id is null ? null : zip.GetEntry("xl/_rels/workbook.xml.rels"), "Relationship"))
        {
            if (element.GetAttribute("Id") == id)
            {
                target = element.GetAttribute("Target");
                break;
            }
        }

        return target is null ? null : zip.GetEntry(target.StartsWith('/') ? target[1..] : "xl/" + target);
    }

    private static IEnumerable<XmlReader> Elements(ZipArchiveEntry? entry, string name)
    {
        if (entry is null)
        {
            yield break;
        }

        using var reader = Open(entry);
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == name)
            {
                yield return reader;
            }
        }
    }

    /// <summary>Most price lists have no such cell, and looking for a few letters is much faster than reading the sheet.</summary>
    private static bool IsWorthReading(ZipArchiveEntry part)
    {
        using var content = part.Open();
        var buffer = new byte[64 * 1024];
        var kept = 0;
        while (true)
        {
            var read = content.Read(buffer, kept, buffer.Length - kept);
            var known = buffer.AsSpan(0, kept + read);
            if (known.IndexOf("<f"u8) >= 0 || known.IndexOf(":f"u8) >= 0 || known.IndexOf("t=\"e\""u8) >= 0 || HasNumberWithComma(known))
            {
                return true;
            }

            if (read == 0)
            {
                return false;
            }

            kept = Math.Min(Tail, known.Length);
            known[^kept..].CopyTo(buffer);
        }
    }

    /// <summary>A comma with nothing but digits between it and the start of the value: &lt;v>12,50&lt;/v>.</summary>
    private static bool HasNumberWithComma(ReadOnlySpan<byte> known)
    {
        while (known.IndexOf((byte)',') is var comma and >= 0)
        {
            var front = known[..comma].TrimEnd("0123456789.,-"u8);
            if (front.Length < comma && front.EndsWith("v>"u8))
            {
                return true;
            }

            known = known[(comma + 1)..];
        }

        return false;
    }

    private static Dictionary<(int Row, int Column), string> Read(ZipArchiveEntry part)
    {
        var found = new Dictionary<(int, int), string>();
        using var reader = Open(part);
        int row = -1, column = -1;
        string? kind = null, formula = null, value = null;
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.LocalName == "c" && Instead(kind, formula, value) is { } text)
            {
                found[(row, column)] = text;
            }

            if (reader.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            switch (reader.LocalName)
            {
                case "row":
                    row = int.TryParse(reader.GetAttribute("r"), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number - 1 : row + 1;
                    column = -1;
                    break;
                case "c":
                    column = reader.GetAttribute("r") is { } at ? Column(at) : column + 1;
                    (kind, formula, value) = (reader.GetAttribute("t"), null, null);
                    break;
                case "f":
                    formula = Text(reader);
                    break;
                case "v":
                    value = Text(reader);
                    break;
            }
        }

        return found;
    }

    /// <summary>What a cell holds instead of its value, null when the value is right.</summary>
    /// <param name="value">Null when there is not even an empty one. A calculated text may well be empty, and then it stands there as an empty value.</param>
    private static string? Instead(string? kind, string? formula, string? value) => kind switch
    {
        "e" => string.IsNullOrEmpty(value) ? "#ERROR" : value,
        "inlineStr" => null,
        "str" when value is not null => null,
        null or "n" when value?.Contains(',') == true => value,
        _ => formula is not null && string.IsNullOrEmpty(value) ? "=" + formula : null,
    };

    /// <summary>The text of the element. The reader stays inside of it, so nothing behind it is skipped.</summary>
    private static string Text(XmlReader reader)
    {
        if (reader.IsEmptyElement || !reader.Read())
        {
            return string.Empty;
        }

        return reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.SignificantWhitespace ? reader.Value : string.Empty;
    }

    /// <summary>AB12 is column 27, counted from zero.</summary>
    private static int Column(string at)
    {
        var column = 0;
        foreach (var c in at.TakeWhile(char.IsAsciiLetter))
        {
            column = (column * 26) + char.ToUpperInvariant(c) - 'A' + 1;
        }

        return column - 1;
    }

    private static XmlReader Open(ZipArchiveEntry entry) => XmlReader.Create(entry.Open(), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, CloseInput = true });
}
