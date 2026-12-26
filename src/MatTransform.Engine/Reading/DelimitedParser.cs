using System.Text;

namespace MatTransform.Engine.Reading;

/// <summary>
/// Reads CSV the way it really arrives. Quotes, doubled quotes and line breaks inside quotes work as they should. Suppliers also write <c>"Rohr 1/2""</c> and
/// <c>Rohr 1/2" lang</c>, and a quote that does not belong to a pair must not swallow the rows below it.
/// </summary>
internal static class DelimitedParser
{
    /// <summary>A picture as text may be that long. Beyond it the opening quote was no opening quote, so that a single one never takes the whole file into memory.</summary>
    private const int LongestCell = 20_000_000;

    /// <param name="shape">What a row of this file looks like, null when nobody knows yet.</param>
    public static IEnumerable<List<string>> Read(IEnumerable<string> text, char delimiter, RowShape? shape = null)
    {
        using var lines = new LineSource(text);
        while (lines.Next() is { } line)
        {
            var cells = new List<string>();
            var position = 0;
            while (true)
            {
                cells.Add(Cell(lines, delimiter, shape, cells, ref line, ref position));
                if (position >= line.Length)
                {
                    break;
                }

                position++; // the delimiter
            }

            yield return cells;
        }
    }

    /// <param name="before">The cells of the row in front of this one.</param>
    private static string Cell(LineSource lines, char delimiter, RowShape? shape, List<string> before, ref string line, ref int position)
    {
        var start = position;
        while (start < line.Length && line[start] == ' ')
        {
            start++;
        }

        if (start < line.Length && line[start] == '"' && delimiter != '"' && Quoted(lines, delimiter, shape, before, ref line, start, ref position) is { } quoted)
        {
            return WithoutFormula(quoted);
        }

        var from = position;
        if (line.AsSpan(start).StartsWith("=\"") && line.IndexOf('"', start + 2) is var close and > 0 && EndsAt(line, close + 1, delimiter) is { } behind)
        {
            position = behind;
        }
        else
        {
            var end = line.IndexOf(delimiter, position);
            position = end < 0 ? line.Length : end;
        }

        return WithoutFormula(line[from..position]);
    }

    /// <summary>="00042" keeps Excel from taking the zeros away. What is meant is 00042.</summary>
    private static string WithoutFormula(string cell) =>
        cell.Trim() is ['=', '"', .., '"'] formula && formula.IndexOf('"', 2) == formula.Length - 1 ? formula[2..^1] : cell;

    /// <summary>The cell between two quotes, or null when the first quote has no partner. Then nothing was consumed.</summary>
    private static string? Quoted(LineSource lines, char delimiter, RowShape? shape, List<string> before, ref string line, int open, ref int position)
    {
        var text = new StringBuilder();
        var current = line;
        var i = open + 1;
        var stray = false;

        // the lines behind the first one, and how many of them up to the current one are rows of their own
        var taken = new List<string>();
        var rows = 0;

        // a text may begin in a row without its last cells; a row that is complete before the text comes to an end is one by itself
        bool? isComplete = null;

        // "Rohr 1/2"" ends here when it turns out that the two quotes were no doubled one
        (string Text, int Lines, int Position)? otherEnd = null;
        while (true)
        {
            if (i >= current.Length)
            {
                isComplete ??= shape?.IsComplete(line) == true;
                if (rows >= shape?.Enough && (shape.KnowsArticles || isComplete.Value))
                {
                    return GiveUp(ref line, ref position);
                }

                // a quote in the middle and no end on the same line: the first one was not meant as an opening quote either, unless the row needs the next line
                var next = (stray && (shape is null || isComplete.Value)) || text.Length > LongestCell ? null : lines.Next();
                if (next is null)
                {
                    return GiveUp(ref line, ref position);
                }

                rows = shape?.IsRow(next) == true ? rows + 1 : 0;
                taken.Add(next);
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
                if (otherEnd is null && EndsAt(current, i, delimiter) is { } behind)
                {
                    otherEnd = (text.ToString(), taken.Count, behind);
                }

                continue;
            }

            if (EndsAt(current, i + 1, delimiter) is { } after)
            {
                if (shape is not null && !IsCell(shape, line, after))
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

        // The quote has found a partner. Is it the right one?
        bool IsCell(RowShape shape, string first, int after)
        {
            string[] rest = after < current.Length ? current[(after + 1)..].Split(delimiter) : [];
            string[] row = [.. before, text.ToString(), .. rest];
            if (taken.Count > 0)
            {
                // the last line of a list in the text looks like a row as well, so it only counts when something else speaks against the quote
                var areRows = shape.KnowsArticles
                    ? rows > 0 && (stray || isComplete == true)
                    : rows == taken.Count && shape.IsRow(first) && (shape.HasNumbers || (rows > 1 && before.Count < shape.Cells - 1));
                return !areRows && (!stray || row.Length == shape.Cells);
            }

            // "Profi" Rohr;3/4" and two ditto marks side by side: ";"
            var isDoubtful = text.ToString() is var cell && cell.Contains(delimiter) && (stray || cell.Trim(delimiter, ' ').Length == 0);
            return !isDoubtful || !shape.FitsBetter([.. before, .. first[open..].Split(delimiter)], row);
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

    /// <summary>The next delimiter or the end of the line, null when something else than blanks stands in front of it.</summary>
    private static int? EndsAt(string line, int position, char delimiter)
    {
        while (position < line.Length && line[position] == ' ' && delimiter != ' ')
        {
            position++;
        }

        return position >= line.Length || line[position] == delimiter ? position : null;
    }

    /// <summary>Lines that can be given back when a quote turns out to be none.</summary>
    private sealed class LineSource(IEnumerable<string> lines) : IDisposable
    {
        private readonly IEnumerator<string> _lines = lines.GetEnumerator();
        private readonly Stack<string> _back = new();

        public string? Next() => _back.TryPop(out var known) ? known : _lines.MoveNext() ? _lines.Current : null;

        public void PutBack(List<string> lines)
        {
            for (var i = lines.Count - 1; i >= 0; i--)
            {
                _back.Push(lines[i]);
            }
        }

        public void Dispose() => _lines.Dispose();
    }
}
