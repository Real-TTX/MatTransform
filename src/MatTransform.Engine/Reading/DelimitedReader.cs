using System.Text;
using System.Text.RegularExpressions;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Reading;

internal sealed partial class DelimitedReader : RawReader
{
    /// <summary>In the order in which they win when two fit equally well. The comma is last: it also stands in German numbers.</summary>
    private static readonly char[] Candidates = [';', '\t', '|', ','];
    private const int LinesToLookAt = 50;
    private const int LinesForShape = 200;

    private readonly Stream _stream;
    private readonly Encoding _encoding;
    private readonly bool _saysDelimiter;

    /// <summary>Every line is one cell in quotes and only inside of it a row.</summary>
    private readonly bool _isWrapped;
    private readonly RowShape? _shape;

    public DelimitedReader(Stream stream, ReadOptions options)
    {
        _stream = stream;
        var facts = TextDecoding.Examine(stream);
        Encoding = options.Encoding ?? facts.Encoding;
        DamagedCharacters = facts.DamagedIn(Encoding);
        _encoding = TextDecoding.Get(Encoding);

        var first = Lines().FirstOrDefault();
        _isWrapped = IsWrapped([.. Lines().Where(line => line.Length > 0).Take(LinesToLookAt)]);

        // a line "sep=;" tells Excel the delimiter and is no data
        _saysDelimiter = first is { Length: 5 } && first.StartsWith("sep=", StringComparison.OrdinalIgnoreCase);
        Delimiter = options.Delimiter ?? (_saysDelimiter ? first![4] : Detect());
        _shape = RowShape.Of([.. DelimitedParser.Read(Lines(), Delimiter).Take(LinesForShape)], Delimiter);
    }

    public TextEncoding Encoding { get; }

    public char Delimiter { get; }

    /// <summary>Places in the file that are no characters, as when a name was cut off in the middle of an ü.</summary>
    public int DamagedCharacters { get; }

    public override IEnumerable<RawRow> Rows()
    {
        var number = _saysDelimiter ? 1 : 0;

        // the lines of a row that a break without quotes has cut into pieces, and what they are together
        var pieces = new List<RawRow>();
        List<string> together = [];
        foreach (var line in DelimitedParser.Read(Lines().Skip(number), Delimiter, _shape))
        {
            var cells = Unwrapped(line);
            var row = new RawRow(++number, cells.ConvertAll(Value.Of).ToArray());
            if (pieces.Count > 0 && together.Count + cells.Count - 1 <= _shape!.Cells && GoesOn(cells[0]))
            {
                pieces.Add(row);
                together = [.. together[..^1], $"{together[^1]}\n{cells[0]}", .. cells[1..]];
                if (_shape.IsWhole(together, pieces[0].Cells.Length))
                {
                    yield return new RawRow(pieces[0].Number, together.ConvertAll(Value.Of).ToArray()) { IsJoined = true };
                    pieces.Clear();
                }

                continue;
            }

            foreach (var piece in pieces)
            {
                yield return piece;
            }

            pieces.Clear();
            if (cells.Count > 1 && cells.Count < _shape?.Cells && _shape.IsArticle(cells[0]))
            {
                pieces.Add(row);
                together = cells;
                continue;
            }

            yield return row;
        }

        foreach (var piece in pieces)
        {
            yield return piece;
        }
    }

    /// <summary>
    /// Excel puts a whole line into quotes when it opens a list in a single column and saves it again: <c>"A1,""Rohr, lang"",12.50"</c>. The one cell is a row when it holds
    /// as many cells as the others have.
    /// </summary>
    private List<string> Unwrapped(List<string> cells) =>
        cells is [var only] && _shape is not null && only.Contains(Delimiter) && DelimitedParser.Read(only.Split('\n'), Delimiter).ToList() is [var inner] && inner.Count == _shape.Cells ? inner : cells;

    /// <summary>
    /// When Excel did the same with all lines, the header among them, nothing else tells how many cells there are. The lines inside of the quotes have to be cut alike; in a list with
    /// one column of sentences like "Rohr, lang" they are not, or a blank follows the comma.
    /// </summary>
    private static bool IsWrapped(List<string> lines) => lines.Count > 1 && lines.TrueForAll(line => WholeCell().IsMatch(line)) && Array.Exists(Candidates, delimiter =>
    {
        var rows = DelimitedParser.Read(lines.ConvertAll(Unquoted), delimiter).ToList();
        return rows[0].Count > 1 && rows.TrueForAll(cells => cells.Count == rows[0].Count && !cells.Exists(cell => cell.StartsWith(' ')));
    });

    private static string Unquoted(string line) => line[1..^1].Replace("\"\"", "\"", StringComparison.Ordinal);

    /// <summary>The line begins with words, as the rest of a text does, and not with something that could be the number of another article.</summary>
    private bool GoesOn(string cell) => !string.IsNullOrWhiteSpace(cell) && !_shape!.IsArticle(cell) && (CellTypes.Of(Value.Of(cell)) == CellType.Word || cell.Trim().Contains(' '));

    /// <summary>
    /// The delimiter that cuts the most lines, the header among them. Next to another delimiter a comma between two digits does not count: that one belongs to a price.
    /// When two cut the same lines, the one with a blank behind it is the one that stands in a sentence.
    /// </summary>
    private char Detect()
    {
        var found = Candidates.Select(Try).Where(cut => cut.All > 0).ToList();

        // Artikel / Rohr, lang / Rohr, kurz: one column with sentences or prices in it
        if (found.Count == 0 || found is [{ Delimiter: ',', CleanLines: 0, CutsFirst: false }])
        {
            return Candidates[0];
        }

        var another = found.Exists(cut => cut is { Delimiter: not ',', CleanLines: > 1 });
        return found
            .OrderByDescending(cut => cut.Delimiter == ',' && another ? cut.Clean : cut.All)
            .ThenByDescending(cut => cut.Clean)
            .ThenByDescending(cut => cut.Even)
            .ThenByDescending(cut => cut.FreesNumbers)
            .ThenByDescending(cut => cut.Cells - (cut.Delimiter == ',' ? 1 : 0)) // three prices make up to four cells for the comma
            .First().Delimiter;
    }

    private Cut Try(char candidate)
    {
        // the semicolon of D&uuml;bel divides nothing
        var lines = candidate == ';' ? Lines().Select(line => Entity().Replace(line, "&$1")) : Lines();
        var rows = DelimitedParser.Read(lines, candidate).Where(cells => cells.Exists(cell => !string.IsNullOrWhiteSpace(cell))).Take(LinesToLookAt).ToList();
        var cut = rows.Where(cells => cells.Count > 1).ToList();
        var whole = cut.Where(cells => !IsTorn(cells)).ToList();
        if (whole.Count == 0)
        {
            return new Cut(candidate, 0, 0, 0, 0, 0, FreesNumbers: false, CutsFirst: false);
        }

        // some programs write "sku, name, price": the blank belongs to the delimiter when it cuts most lines, and all of them into the same three or more cells
        var hasBlanks = cut.Count > 1 && cut[0].Count > 2 && cut.TrueForAll(cells => cells.Count == cut[0].Count && !cells.Skip(1).Zip(cells, IsInNumber).All(inNumber => inNumber))
            && cut.Count * 10 >= rows.Count * 6;
        var clean = whole.Count(cells => cells.Skip(1).Zip(cells, (after, before) => !IsInNumber(after, before) && (hasBlanks || !IsInSentence(after, before))).Any(divides => divides));
        var usual = whole.GroupBy(cells => cells.Count).OrderByDescending(group => group.Count()).ThenByDescending(group => group.Key).First();
        double total = rows.Count;
        return new Cut(candidate, whole.Count / total, clean / total - (hasBlanks ? 0.01 : 0), clean, usual.Count() / total, usual.Key,
            whole.Exists(cells => cells.Exists(cell => CellTypes.IsNumber(cell.Trim()))), rows[0].Count > 1);

        static bool IsInSentence(string after, string before) => after.StartsWith(' ') && before.Length > 0;

        bool IsInNumber(string after, string before) => candidate == ',' && before.Length > 0 && after.Length > 0 && char.IsAsciiDigit(before[^1]) && char.IsAsciiDigit(after[0]);
    }

    /// <summary>A quote opens in one cell and closes in the next, so the cut went through a text: <c>A1,"Rohr</c> and <c>verzinkt",1.50</c>.</summary>
    private static bool IsTorn(List<string> cells)
    {
        for (var i = 1; i < cells.Count; i++)
        {
            var (open, close) = (cells[i - 1].LastIndexOf('"'), cells[i].IndexOf('"', StringComparison.Ordinal));
            if (open < 0 || close < 0)
            {
                continue;
            }

            var before = cells[i - 1].AsSpan(0, open).TrimEnd(' ');
            var behind = cells[i].AsSpan(close + 1).TrimStart(' ');
            if ((before.IsEmpty || Candidates.Contains(before[^1])) && (behind.IsEmpty || Candidates.Contains(behind[0])))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The lines without a mark in the middle, as two files put together have it, and without the character 26 at the end of old DOS files.</summary>
    private IEnumerable<string> Lines()
    {
        using var reader = TextDecoding.Open(_stream, _encoding);
        while (reader.ReadLine()?.TrimStart('\uFEFF') is { } line && !(line == "\u001A" && reader.Peek() < 0))
        {
            yield return _isWrapped && WholeCell().IsMatch(line) ? Unquoted(line) : line;
        }
    }

    [GeneratedRegex("^\"(?:[^\"]|\"\")*\"$", RegexOptions.CultureInvariant)]
    private static partial Regex WholeCell();

    [GeneratedRegex("&(#?\\w+);", RegexOptions.CultureInvariant)]
    private static partial Regex Entity();

    /// <summary>What a delimiter does to the first lines, each as a share of them.</summary>
    /// <param name="All">Lines it cuts without going through a text in quotes.</param>
    /// <param name="Clean">Lines it cuts like a delimiter and not like a comma in a number or a sentence. A little less with a blank behind every delimiter.</param>
    /// <param name="CleanLines">Their number.</param>
    /// <param name="Even">Lines with the usual number of cells.</param>
    /// <param name="FreesNumbers">There are cells with nothing but a number.</param>
    /// <param name="CutsFirst">It cuts the first line.</param>
    private readonly record struct Cut(char Delimiter, double All, double Clean, int CleanLines, double Even, int Cells, bool FreesNumbers, bool CutsFirst);
}
