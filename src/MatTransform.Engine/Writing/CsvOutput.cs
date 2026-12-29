using System.Buffers;
using System.Text;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Writing;

internal static class CsvOutput
{
    /// <summary>Characters that Windows-1252 does not have.</summary>
    public static IReadOnlyList<Rune> Unknown(IEnumerable<Rune> characters)
    {
        var known = KnownTo1252();
        return [.. characters.Where(rune => !Holds(known, rune)).Distinct()];
    }

    public static WriteResult Write(Stream stream, CsvFormat format, List<OutputColumn> columns, IEnumerable<ResultRow> rows)
    {
        var delimiter = format.Delimiter.Length == 0 ? ";" : format.Delimiter;
        var known = format.Encoding == OutputEncoding.Windows1252 ? KnownTo1252() : null;
        var changed = new SortedSet<Rune>();
        var guarded = 0;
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

                var value = row.Values[columns[i].Place];
                writer.Write(Cell(Text(columns[i], value), columns[i].IsText, guard: format.GuardFormulas && value.Kind == ValueKind.Text));
            }

            writer.WriteLine();
            count++;
        }

        return new WriteResult(count, changed) { GuardedCells = guarded };

        string Text(OutputColumn column, Value value) => value.Kind switch
        {
            ValueKind.Empty => string.Empty,
            ValueKind.Number => column.NumberText(value).Replace('.', format.DecimalSign),
            ValueKind.Date => column.DateText(value, format.DatePattern),
            ValueKind.YesNo => value.YesNo ? format.Yes : format.No,
            _ => value.AsText(),
        };

        string Cell(string text, bool isText, bool guard = false)
        {
            // first the letters, then the rest: the closest letter to a wide semicolon is a semicolon, and the one to a wide equals sign begins a formula
            if (known is not null && text.AsSpan().ContainsAnyExceptInRange('\0', '\x7F'))
            {
                var strange = false;
                foreach (var rune in text.EnumerateRunes())
                {
                    if (!Holds(known, rune))
                    {
                        strange = true;
                        changed.Add(rune);
                    }
                }

                text = strange ? encoding.GetString(encoding.GetBytes(text)) : text;
            }

            if (guard && IsFormula(text))
            {
                text = "'" + text;
                guarded++;
            }

            var quoted = format.Quotes == CsvQuotes.Always
                || (format.Quotes == CsvQuotes.Text && isText)
                || text.AsSpan().ContainsAny(special)
                || (text.Length > 0 && (text[0] == ' ' || text[^1] == ' '));
            return quoted ? $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : text;
        }
    }

    /// <summary>What Excel would run. -12,50 and +49 30 1234 begin like a formula and are none, so a sign needs a letter behind it.</summary>
    private static bool IsFormula(string text) => text.Length > 0 && (text[0] is '=' or '@' or '\t' or '\r' or '\n' || (text[0] is '+' or '-' && text.Any(char.IsLetter)));

    private static bool Holds(HashSet<char> known, Rune rune) => rune.IsAscii || (rune.IsBmp && known.Contains((char)rune.Value));

    private static HashSet<char> KnownTo1252()
    {
        var bytes = Enumerable.Range(128, 128).Select(number => (byte)number).ToArray();
        return [.. TextDecoding.Get(TextEncoding.Windows1252).GetChars(bytes)];
    }
}
