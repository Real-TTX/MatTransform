using System.IO.Compression;
using System.Xml;

namespace MatTransform.Engine.Reading;

/// <summary>The XML of one sheet in an XLSX file, for what the reader for Excel does not tell.</summary>
internal static class SheetXml
{
    /// <param name="read">Looks at the part of the ZIP file that holds the sheet.</param>
    /// <returns>Nothing when the file is no XLSX, or its sheet is not where it should be.</returns>
    public static T? Read<T>(Stream stream, string sheet, Func<ZipArchiveEntry, T?> read)
        where T : class
    {
        stream.Position = 0;
        Span<byte> start = stackalloc byte[2];
        if (stream.ReadAtLeast(start, 2, throwOnEndOfStream: false) < 2 || !start.SequenceEqual("PK"u8))
        {
            return null;
        }

        try
        {
            stream.Position = 0;
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            return Part(zip, sheet) is { } part ? read(part) : null;
        }
        catch (Exception e) when (e is InvalidDataException or XmlException)
        {
            // the sheet itself is read without trouble, so this is no reason to refuse it
            return null;
        }
    }

    public static XmlReader Open(ZipArchiveEntry entry) => XmlReader.Create(entry.Open(), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, CloseInput = true });

    /// <summary>AB12 is column 27, counted from zero.</summary>
    public static int Column(string at)
    {
        var column = 0;
        foreach (var c in at.TakeWhile(char.IsAsciiLetter))
        {
            column = (column * 26) + char.ToUpperInvariant(c) - 'A' + 1;
        }

        return column - 1;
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
}
