using System.Buffers;
using System.Text;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Writing;

internal static class CsvOutput
{
    public static WriteResult Write(Stream stream, CsvFormat format, List<OutputColumn> columns, IEnumerable<ResultRow> rows)
    {
        var delimiter = format.Delimiter.Length == 0 ? ";" : format.Delimiter;
        var known = format.Encoding == OutputEncoding.Windows1252 ? KnownTo1252() : null;
        var changed = new SortedSet<Rune>();
        var encoding = format.Encoding == OutputEncoding.Windows1252 ? TextDecoding.Get(TextEncoding.Windows1252) : new UTF8Encoding(format.Encoding == OutputEncoding.Utf8WithMark);

        // with ~|~ between the cells even a single ~ at the end of one would move the border
        var special = SearchValues.Create([.. delimiter, '"', '\r', '\n']);
        using var writer = new StreamWriter(stream, encoding, bufferSize: 64 * 1024, leaveOpen: true) { NewLine = format.WindowsLineEnds ? "\r\n" : "\n" };
        if (format.Header)
        {
            writer.WriteLine(string.Join(delimiter, columns.Select(column => Cell(column.Field.TechnicalName, isText: true))));
        }

        var count = 0;
        foreach (var row in rows)
        {
            for (var i = 0; i < columns.Count; i++)
            {
                if (i > 0)
                {
                    writer.Write(delimiter);
                }

                writer.Write(Cell(Text(columns[i], row.Values[columns[i].Place]), columns[i].IsText));
            }

            writer.WriteLine();
            count++;
        }

        return new WriteResult(count, changed);

        string Text(OutputColumn column, Value value) => value.Kind switch
        {
            ValueKind.Empty => string.Empty,
            ValueKind.Number => column.NumberText(value).Replace('.', format.DecimalSign),
            ValueKind.Date => column.DateText(value, format.DatePattern),
            ValueKind.YesNo => value.YesNo ? format.Yes : format.No,
            _ => value.AsText(),
        };

        string Cell(string text, bool isText)
        {
            // first the letters, then the quotes: the closest letter to a wide semicolon is a semicolon
            if (known is not null && text.AsSpan().ContainsAnyExceptInRange('\0', '\x7F'))
            {
                var strange = false;
                foreach (var rune in text.EnumerateRunes())
                {
                    if (rune.Value > 127 && !(rune.IsBmp && known.Contains((char)rune.Value)))
                    {
                        strange = true;
                        changed.Add(rune);
                    }
                }

                text = strange ? encoding.GetString(encoding.GetBytes(text)) : text;
            }

            var quoted = format.Quotes == CsvQuotes.Always
                || (format.Quotes == CsvQuotes.Text && isText)
                || text.AsSpan().ContainsAny(special)
                || (text.Length > 0 && (text[0] == ' ' || text[^1] == ' '));
            return quoted ? $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : text;
        }
    }

    private static HashSet<char> KnownTo1252()
    {
        var bytes = Enumerable.Range(128, 128).Select(number => (byte)number).ToArray();
        return [.. TextDecoding.Get(TextEncoding.Windows1252).GetChars(bytes)];
    }
}
