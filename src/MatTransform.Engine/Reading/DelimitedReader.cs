using System.Text;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Reading;

internal sealed class DelimitedReader : RawReader
{
    /// <summary>In the order in which they win when two fit equally well. The comma is last: it also stands in German numbers.</summary>
    private static readonly char[] Candidates = [';', '\t', '|', ','];
    private const int LinesToLookAt = 50;
    private const int LinesForShape = 200;

    private readonly Stream _stream;
    private readonly Encoding _encoding;
    private readonly bool _saysDelimiter;
    private readonly RowShape? _shape;

    public DelimitedReader(Stream stream, ReadOptions options)
    {
        _stream = stream;
        var facts = TextDecoding.Examine(stream);
        Encoding = options.Encoding ?? facts.Encoding;
        DamagedCharacters = Encoding == TextEncoding.Utf8 ? facts.Damaged : 0;
        _encoding = TextDecoding.Get(Encoding);

        using var reader = OpenText();
        var first = reader.ReadLine();

        // a line "sep=;" tells Excel the delimiter and is no data
        _saysDelimiter = first is { Length: 5 } && first.StartsWith("sep=", StringComparison.OrdinalIgnoreCase);
        Delimiter = options.Delimiter ?? (_saysDelimiter ? first![4] : Detect());
        using var again = OpenText();
        _shape = RowShape.Of(DelimitedParser.Read(again, Delimiter).Take(LinesForShape), Lines().Take(LinesForShape), Delimiter);
    }

    public TextEncoding Encoding { get; }

    public char Delimiter { get; }

    /// <summary>Places in the file that are no characters, as when a name was cut off in the middle of an ü.</summary>
    public int DamagedCharacters { get; }

    public override IEnumerable<RawRow> Rows()
    {
        using var reader = OpenText();
        var number = 0;
        if (_saysDelimiter)
        {
            reader.ReadLine();
            number++;
        }

        foreach (var cells in DelimitedParser.Read(reader, Delimiter, _shape))
        {
            yield return new RawRow(++number, cells.ConvertAll(Value.Of).ToArray());
        }
    }

    /// <summary>
    /// The delimiter that cuts the most lines, the header among them. Next to another delimiter a comma between two digits does not count: that one belongs to a price.
    /// When two cut the same lines, the one with a blank behind it is the one that stands in a sentence.
    /// </summary>
    private char Detect()
    {
        var found = Candidates.Select(Try).Where(cut => cut.All > 0).ToList();
        if (found.Count == 0)
        {
            return Candidates[0];
        }

        var another = found.Exists(cut => cut.Delimiter != ',' && cut.All >= 0.5);
        return found
            .OrderByDescending(cut => cut.Delimiter == ',' && another ? cut.Clean : cut.All)
            .ThenByDescending(cut => cut.Clean)
            .ThenByDescending(cut => cut.Even)
            .ThenByDescending(cut => cut.Cells - (cut.Delimiter == ',' ? 1 : 0)) // three prices make up to four cells for the comma
            .First().Delimiter;
    }

    private Cut Try(char candidate)
    {
        using var reader = OpenText();
        var rows = DelimitedParser.Read(reader, candidate).Where(cells => cells.Exists(cell => !string.IsNullOrWhiteSpace(cell))).Take(LinesToLookAt).ToList();
        var whole = rows.Where(cells => cells.Count > 1 && !IsTorn(cells)).ToList();
        if (whole.Count == 0)
        {
            return new Cut(candidate, 0, 0, 0, 0);
        }

        var usual = whole.GroupBy(cells => cells.Count).OrderByDescending(group => group.Count()).ThenByDescending(group => group.Key).First();
        double total = rows.Count;
        return new Cut(candidate, whole.Count / total, whole.Count(IsClean) / total, usual.Count() / total, usual.Key);

        bool IsClean(List<string> cells)
        {
            for (var i = 1; i < cells.Count; i++)
            {
                var (before, after) = (cells[i - 1], cells[i]);
                var inSentence = after.StartsWith(' ') && before.Length > 0;
                var inNumber = candidate == ',' && before.Length > 0 && after.Length > 0 && char.IsAsciiDigit(before[^1]) && char.IsAsciiDigit(after[0]);
                if (!inSentence && !inNumber)
                {
                    return true;
                }
            }

            return false;
        }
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

    private IEnumerable<string> Lines()
    {
        using var reader = OpenText();
        while (reader.ReadLine() is { } line)
        {
            yield return line;
        }
    }

    private StreamReader OpenText() => TextDecoding.Open(_stream, _encoding);

    /// <summary>What a delimiter does to the first lines, each as a share of them.</summary>
    /// <param name="All">Lines it cuts without going through a text in quotes.</param>
    /// <param name="Clean">Lines it cuts like a delimiter and not like a comma in a number or a sentence.</param>
    /// <param name="Even">Lines with the usual number of cells.</param>
    private readonly record struct Cut(char Delimiter, double All, double Clean, double Even, int Cells);
}
