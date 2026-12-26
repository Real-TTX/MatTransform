using System.Text;

namespace MatTransform.Engine.Reading;

/// <summary>
/// Reads CSV the way it really arrives. Quotes, doubled quotes and line breaks inside quotes work as they should. Suppliers also write <c>"Rohr 1/2""</c> and
/// <c>Rohr 1/2" lang</c>, and a quote that does not belong to a pair must not swallow the rows below it.
/// </summary>
internal static class DelimitedParser
{
    /// <summary>No description is longer. Beyond that the opening quote was no opening quote.</summary>
    private const int LongestCell = 1_000_000;

    /// <param name="shape">What a row of this file looks like, null when nobody knows yet.</param>
    public static IEnumerable<List<string>> Read(TextReader reader, char delimiter, RowShape? shape = null)
    {
        var lines = new LineSource(reader);
        while (lines.Next() is { } line)
        {
            var cells = new List<string>();
            var position = 0;
            while (true)
            {
                cells.Add(Cell(lines, delimiter, shape, ref line, ref position));
                if (position >= line.Length)
                {
                    break;
                }

                position++; // the delimiter
            }

            yield return cells;
        }
    }

    private static string Cell(LineSource lines, char delimiter, RowShape? shape, ref string line, ref int position)
    {
        var start = position;
        while (start < line.Length && line[start] == ' ')
        {
            start++;
        }

        if (start < line.Length && line[start] == '"' && delimiter != '"' && Quoted(lines, delimiter, shape, ref line, start, ref position) is { } quoted)
        {
            return quoted;
        }

        var end = line.IndexOf(delimiter, position);
        end = end < 0 ? line.Length : end;
        var cell = line[position..end];
        position = end;
        return cell;
    }

    /// <summary>The cell between two quotes, or null when the first quote has no partner. Then nothing was consumed.</summary>
    private static string? Quoted(LineSource lines, char delimiter, RowShape? shape, ref string line, int open, ref int position)
    {
        var text = new StringBuilder();
        var current = line;
        var i = open + 1;
        var stray = false;
        var rows = 0;

        // the line with the opening quote is a complete row by itself; known as soon as the cell reaches the next line
        bool? isRow = null;
        var taken = new List<string>();

        // "Rohr 1/2"" ends here when it turns out that the two quotes were no doubled one
        (string Text, int Lines, int Position)? otherEnd = null;
        while (true)
        {
            if (i >= current.Length)
            {
                // a quote in the middle and no end on the same line: the first one was not meant as an opening quote either
                var next = stray || text.Length > LongestCell ? null : lines.Next();
                if (next is null)
                {
                    return GiveUp(ref line, ref position);
                }

                isRow ??= shape?.Fits(line) == true;
                rows = isRow.Value && shape!.Fits(next) ? rows + 1 : 0;
                taken.Add(next);
                if (isRow.Value && rows >= shape!.Enough)
                {
                    return GiveUp(ref line, ref position);
                }

                text.Append('\n');
                current = next;
                i = 0;
                continue;
            }

            var c = current[i];
            if (c != '"')
            {
                text.Append(c);
                i++;
                continue;
            }

            if (i + 1 < current.Length && current[i + 1] == '"')
            {
                text.Append('"');
                i += 2;
                if (otherEnd is null && EndsAt(i, out var behind))
                {
                    otherEnd = (text.ToString(), taken.Count, behind);
                }

                continue;
            }

            if (EndsAt(i + 1, out var after))
            {
                // a cell over several lines, each of which is a complete row by itself, is no cell
                if (isRow == true && shape!.HasNumbers && rows == taken.Count)
                {
                    return GiveUp(ref line, ref position);
                }

                line = current;
                position = after;
                return text.ToString();
            }

            if (i == 0 || (current[i - 1] == delimiter && (taken.Count > 0 || i - 1 != open)))
            {
                // the next cell opens here, so this one was never closed
                return GiveUp(ref line, ref position);
            }

            stray = true;
            text.Append('"');
            i++;
        }

        bool EndsAt(int at, out int end)
        {
            end = at;
            while (end < current.Length && current[end] == ' ' && delimiter != ' ')
            {
                end++;
            }

            return end >= current.Length || current[end] == delimiter;
        }

        string? GiveUp(ref string line, ref int position)
        {
            var keep = otherEnd?.Lines ?? 0;
            lines.PutBack(taken[keep..]);
            if (otherEnd is not { } end)
            {
                return null;
            }

            line = keep == 0 ? line : taken[keep - 1];
            position = end.Position;
            return end.Text;
        }
    }

    /// <summary>Lines that can be given back when a quote turns out to be none.</summary>
    private sealed class LineSource(TextReader reader)
    {
        private readonly Stack<string> _back = new();

        public string? Next()
        {
            if (_back.TryPop(out var known))
            {
                return known;
            }

            // two files put together have a second mark in the middle, and old DOS programs end a file with the character 26
            var line = reader.ReadLine()?.TrimStart('\uFEFF');
            return line == "\u001A" && reader.Peek() < 0 ? null : line;
        }

        public void PutBack(List<string> lines)
        {
            for (var i = lines.Count - 1; i >= 0; i--)
            {
                _back.Push(lines[i]);
            }
        }
    }
}

/// <summary>What the rows of a file have in common: how many cells, and which of them hold numbers. Found without looking at quotes, because it helps to judge them.</summary>
internal sealed class RowShape
{
    private readonly char _delimiter;
    private readonly int _cells;
    private readonly int[] _numbers;

    private RowShape(char delimiter, int cells, int[] numbers)
    {
        _delimiter = delimiter;
        _cells = cells;
        _numbers = numbers;
    }

    public bool HasNumbers => _numbers.Length > 0;

    /// <summary>So many rows in a row inside of one cell are no accident.</summary>
    public int Enough => HasNumbers ? 3 : 20;

    /// <param name="rows">The first rows, read with quotes. Those over several lines may be right or wrong, so only the others say how many cells a row has.</param>
    /// <param name="lines">The first lines as they stand in the file.</param>
    /// <returns>Null when the rows have too little in common.</returns>
    public static RowShape? Of(IEnumerable<List<string>> rows, IEnumerable<string> lines, char delimiter)
    {
        var usual = rows.Where(row => row.Count > 1 && !row.Exists(cell => cell.Contains('\n', StringComparison.Ordinal))).GroupBy(row => row.Count)
            .OrderByDescending(group => group.Count()).ThenByDescending(group => group.Key).FirstOrDefault()?.Key;
        if (usual is not { } cells)
        {
            return null;
        }

        var same = lines.Select(line => line.Split(delimiter)).Where(line => line.Length == cells).ToList();
        var numbers = Enumerable.Range(0, cells).Where(i => same.Count(line => CellTypes.IsNumber(Bare(line[i]))) * 10 >= same.Count * 6).ToArray();
        return same.Count == 0 || (cells < 3 && numbers.Length == 0) ? null : new RowShape(delimiter, cells, numbers);
    }

    public bool Fits(string line)
    {
        var cells = line.Split(_delimiter);
        return cells.Length == _cells && Array.TrueForAll(_numbers, i => Bare(cells[i]).Length == 0 || CellTypes.IsNumber(Bare(cells[i]))) && (!HasNumbers || Array.Exists(_numbers, i => Bare(cells[i]).Length > 0));
    }

    private static string Bare(string cell) => cell.Trim(' ', '"');
}
