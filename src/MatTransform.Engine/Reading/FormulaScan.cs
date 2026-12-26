using System.Globalization;
using System.IO.Compression;
using System.Xml;

namespace MatTransform.Engine.Reading;

/// <summary>
/// Finds the formulas in an XLSX file that no program has calculated yet. The reader for Excel sees an empty cell there, and a price list without prices would go out without a word.
/// </summary>
internal static class FormulaScan
{
    private static readonly Dictionary<(int Row, int Column), string> None = [];

    /// <returns>The formulas by row and column, both counted from zero.</returns>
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
            return Part(zip, sheet) is { } part && HasFormulas(part) ? Read(part) : None;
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

    /// <summary>Most price lists have none, and looking for the few letters is much faster than reading the sheet.</summary>
    private static bool HasFormulas(ZipArchiveEntry part)
    {
        using var content = part.Open();
        var buffer = new byte[64 * 1024];
        var kept = 0;
        while (true)
        {
            var read = content.Read(buffer, kept, buffer.Length - kept);
            var known = buffer.AsSpan(0, kept + read);
            if (known.IndexOf("<f"u8) >= 0 || known.IndexOf(":f"u8) >= 0)
            {
                return true;
            }

            if (read == 0)
            {
                return false;
            }

            buffer[0] = known[^1];
            kept = 1;
        }
    }

    private static Dictionary<(int Row, int Column), string> Read(ZipArchiveEntry part)
    {
        var found = new Dictionary<(int, int), string>();
        using var reader = Open(part);
        int row = -1, column = -1;
        string? formula = null;
        var hasValue = false;
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.LocalName == "c" && formula is not null && !hasValue)
            {
                found[(row, column)] = "=" + formula;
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
                    (formula, hasValue) = (null, false);
                    break;
                case "f":
                    formula = Text(reader);
                    break;
                case "v":
                    hasValue = Text(reader).Length > 0;
                    break;
                case "is":
                    hasValue = true;
                    break;
            }
        }

        return found;
    }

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
