using MatTransform.Engine.Values;

namespace MatTransform.Core.Bench;

/// <summary>Counts how the values of one column are written while the rows go by.</summary>
internal sealed class ColumnCount
{
    private const int MostShapes = 50;
    private const int MostValues = 20;
    private const int LongestValue = 60;

    private readonly Dictionary<string, Group> _shapes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Group> _values = new(StringComparer.Ordinal);
    private readonly HashSet<string> _others = new(StringComparer.Ordinal);
    private int _otherPatterns;
    private bool _hasManyValues;
    private int _filled;
    private Group? _shape;
    private Group? _value;

    /// <summary>Takes the next value.</summary>
    /// <returns>Whether the row is one of the first of its kind and worth keeping.</returns>
    public bool Add(Value value, int row)
    {
        Span<char> room = stackalloc char[Spelling.Longest];
        ReadOnlySpan<char> shape = room[..Spelling.Write(value, room)];
        _filled += value.IsBlank ? 0 : 1;
        var isPattern = Spelling.KindOf(shape) == SpellingKind.Pattern;
        _shape = Find(_shapes, shape, value, isPattern ? MostShapes : 2 * MostShapes); // names have endless patterns, and they must not take the place of what is written in one of a few ways
        if (_shape is null)
        {
            _otherPatterns += isPattern ? 1 : 0;
            if (_others.Count < 1_000)
            {
                _others.GetAlternateLookup<ReadOnlySpan<char>>().Add(shape);
            }
        }

        var keep = _shape?.Add(row) ?? false;
        _value = null;
        if (!_hasManyValues)
        {
            var text = value.IsBlank ? "" : value.AsText();
            _value = text.Length > LongestValue ? null : Find(_values, text, value, MostValues);
            if (_value is null)
            {
                _hasManyValues = true;
                _values.Clear();
            }
            else
            {
                keep |= _value.Add(row);
            }
        }

        return keep;
    }

    /// <summary>The value that was taken last is an error in this field.</summary>
    public void MarkBad(string field)
    {
        _shape?.BadFor.Add(field);
        _value?.BadFor.Add(field);
    }

    public ColumnTally Result()
    {
        var different = _values.Count(value => value.Key.Length > 0);
        var few = !_hasManyValues && different * 2 <= _filled; // a value for each row says nothing
        return new ColumnTally(few ? Sorted(_values.Values, group => Spelling.Same(group.First)) : null, Sorted(_shapes.Values, group => Spelling.Of(group.First)), _others.Count, _otherPatterns);
    }

    private static IReadOnlyList<SpellingCount> Sorted(IEnumerable<Group> groups, Func<Group, string> spelling) =>
        [.. groups.OrderByDescending(group => group.Rows).Select(group => new SpellingCount(spelling(group), group.Rows, group.First, group.FirstRows, group.BadFor))];

    private static Group? Find(Dictionary<string, Group> groups, ReadOnlySpan<char> key, Value value, int most)
    {
        var lookup = groups.GetAlternateLookup<ReadOnlySpan<char>>();
        if (!lookup.TryGetValue(key, out var group) && groups.Count < most)
        {
            lookup[key] = group = new Group(value);
        }

        return group;
    }

    private sealed class Group(Value first)
    {
        private const int RowsToName = 6;

        public Value First { get; } = first;

        public int Rows { get; private set; }

        public List<int> FirstRows { get; } = new(RowsToName);

        public HashSet<string> BadFor { get; } = new(StringComparer.Ordinal);

        public bool Add(int row)
        {
            Rows++;
            if (FirstRows.Count == RowsToName)
            {
                return false;
            }

            FirstRows.Add(row);
            return true;
        }
    }
}
