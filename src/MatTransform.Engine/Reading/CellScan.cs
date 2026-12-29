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
    public static IReadOnlyDictionary<(int Row, int Column), string> Find(Stream stream, string sheet) => SheetXml.Read(stream, sheet, part => IsWorthReading(part) ? Read(part) : None) ?? None;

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
        using var reader = SheetXml.Open(part);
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
                    column = reader.GetAttribute("r") is { } at ? SheetXml.Column(at) : column + 1;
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
}
