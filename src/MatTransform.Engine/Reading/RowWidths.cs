using System.Globalization;
using System.IO.Compression;
using System.Xml;

namespace MatTransform.Engine.Reading;

/// <summary>
/// Finds out how far the cells reach in each row of an XLSX sheet. One stray cell at the far right makes every row of the sheet 16,384 cells wide for the reader, and looking at all of
/// them takes many times as long as reading the list.
/// </summary>
internal static class RowWidths
{
    /// <summary>In a narrower sheet looking at every cell is faster than reading it once more.</summary>
    public const int Wide = 1000;
    private const int MostRows = 1_048_576;

    /// <returns>The number of cells up to the last one, for each row from the first. Nothing when the sheet does not say it clearly.</returns>
    public static IReadOnlyList<int>? Find(Stream stream, string sheet) => SheetXml.Read(stream, sheet, Read);

    private static List<int>? Read(ZipArchiveEntry part)
    {
        var widths = new List<int>();
        var (inRows, row, column) = (false, -1, -1);
        using var reader = SheetXml.Open(part);
        while (reader.Read())
        {
            if (reader.LocalName == "sheetData")
            {
                inRows = reader.NodeType == XmlNodeType.Element && !reader.IsEmptyElement;
            }
            else if (inRows && reader.NodeType == XmlNodeType.Element && reader.LocalName == "row")
            {
                var before = row;
                (row, column) = (int.TryParse(reader.GetAttribute("r"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number - 1 : row + 1, -1);
                if (row <= before || row >= MostRows)
                {
                    return null; // rows in disorder: the reader numbers them in its own way
                }

                while (widths.Count <= row)
                {
                    widths.Add(0);
                }
            }
            else if (inRows && row >= 0 && reader.NodeType == XmlNodeType.Element && reader.LocalName == "c")
            {
                column = reader.GetAttribute("r") is { Length: > 1 } at && char.IsAsciiLetter(at[0]) && char.IsAsciiDigit(at[^1]) ? SheetXml.Column(at) : column + 1;
                widths[row] = Math.Max(widths[row], column + 1);
            }
        }

        return widths;
    }
}
