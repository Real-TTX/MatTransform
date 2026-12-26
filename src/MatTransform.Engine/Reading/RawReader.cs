using MatTransform.Engine.Values;

namespace MatTransform.Engine.Reading;

/// <summary>One row as it stands in the file, before anything is known about the columns.</summary>
/// <param name="Number">The number of the row in the file, counted from one. In Excel it is the one at the edge of the sheet.</param>
internal readonly record struct RawRow(int Number, Value[] Cells)
{
    public bool IsBlank => Array.TrueForAll(Cells, cell => cell.IsBlank);

    /// <summary>A break without quotes had cut the row of a CSV into several lines.</summary>
    public bool IsJoined { get; init; }

    /// <summary>The columns whose value came down from a merged cell of Excel, with the number of the row it stands in. Null when there are none.</summary>
    public IReadOnlyDictionary<int, int>? FromAbove { get; init; }

    /// <summary>The columns a merged cell with a number reaches into from the left.</summary>
    public IReadOnlyList<int>? CoveredByNumber { get; init; }
}

/// <summary>A sheet or a list inside the file.</summary>
/// <param name="Id">What <see cref="ReadOptions.List"/> takes.</param>
/// <param name="Rows">The number of rows, null when finding out would mean reading all of them.</param>
public sealed record SourceList(string Id, string Name, int? Rows);

/// <summary>Reads one kind of file from start to end, as often as asked.</summary>
internal abstract class RawReader
{
    /// <summary>The sheets or lists to choose from. Empty when the file has just the one.</summary>
    public IReadOnlyList<SourceList> Lists { get; protected init; } = [];

    /// <summary>The one that is read.</summary>
    public string? List { get; protected init; }

    /// <summary>The names in the order of the cells when the file names every value, as JSON and XML do. Complete after all rows were read once. Null when the names stand in a row.</summary>
    public virtual IReadOnlyList<string>? Names => null;

    public abstract IEnumerable<RawRow> Rows();
}

/// <summary>Gives every name in JSON and XML its place, in the order in which they turn up.</summary>
internal sealed class NameList
{
    private readonly Dictionary<string, int> _places = new(StringComparer.Ordinal);
    private readonly List<string> _names = [];

    public IReadOnlyList<string> Names => _names;

    /// <summary>Numbers the values of one row that have the same name: the second picture of an article is image_2. Nothing gets lost.</summary>
    public static List<KeyValuePair<string, Value>> Number(IEnumerable<KeyValuePair<string, Value>> values)
    {
        var numbered = new List<KeyValuePair<string, Value>>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        var next = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (name, value) in values)
        {
            var free = name;
            while (!used.Add(free))
            {
                var number = next.GetValueOrDefault(name, 2);
                next[name] = number + 1;
                free = $"{name}_{number}";
            }

            numbered.Add(KeyValuePair.Create(free, value));
        }

        return numbered;
    }

    public Value[] ToCells(List<KeyValuePair<string, Value>> values)
    {
        foreach (var (name, _) in values)
        {
            if (_places.TryAdd(name, _names.Count))
            {
                _names.Add(name);
            }
        }

        var cells = new Value[_names.Count];
        foreach (var (name, value) in values)
        {
            cells[_places[name]] = value;
        }

        return cells;
    }
}
