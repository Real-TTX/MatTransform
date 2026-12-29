using MatTransform.Engine.Values;

namespace MatTransform.Engine.Reading;

/// <summary>A place in a JSON or XML file, with everything that has the same path: a list, an object or element in it, or a simple value. Attributes are values with an @ in front.</summary>
internal sealed class ListNode(string name, ListNode? parent)
{
    /// <summary>So many values are enough to see whether they are amounts, and so many whether they are all different.</summary>
    private const int AmountsToSee = 100;
    private const int LabelsToSee = 1000;
    private const int LongestLabel = 200;

    /// <summary>Which values came again in the whole file, and then inside of one entry of every place around this one, the nearest first.</summary>
    private readonly List<SameValues> _repeats = [];
    private int _labels;
    private int _looks;
    private bool _hasWords;

    /// <summary>Counted when the whole file is known.</summary>
    private int? _inside;

    public string Name { get; } = name;

    public ListNode? Parent { get; } = parent;

    public string Path { get; } = parent is null or { Path.Length: 0 } ? name : $"{parent.Path}/{name}";

    /// <summary>In the order in which they turn up.</summary>
    public OrderedDictionary<string, ListNode> Children { get; } = new(StringComparer.Ordinal);

    public ValueName Meaning { get; } = ValueName.Of(name);

    public int Rows { get; set; }

    /// <summary>A list in JSON, or an element that occurs at least twice inside of the same parent.</summary>
    public bool Repeats { get; set; }

    /// <summary>The most entries a single list here has.</summary>
    public int Longest { get; set; } = 1;

    /// <summary>The values inside get columns of their own.</summary>
    public bool Opens => ValuesInside.Fit(Longest, Inside);

    /// <summary>How many columns come out of it.</summary>
    private int Width => Opens ? Longest * Inside : 1;

    private int Inside => _inside ??= Children.Count == 0 ? 1 : Children.Values.Sum(child => child.Width);

    /// <summary>The entries of the list are objects or lists and not just words.</summary>
    public bool HoldsRecords { get; set; }

    /// <summary>Is no list, but may be the only article of the file. The user can choose it like a list.</summary>
    public bool IsArticle { get; set; }

    public bool HasText { get; private set; }

    /// <summary>Some values are numbers, with or without a currency.</summary>
    public bool HasAmounts { get; private set; }

    /// <summary>A number, an id or a name. Lists from SAP call the number of the article "material", but Holz is no label.</summary>
    public bool IsLabel => HasText && (Meaning.IsLabel || (Meaning.IsMaterial && !_hasWords));

    /// <summary>Has values inside and not just a word.</summary>
    public bool IsRecord => HoldsRecords || Children.Count > 0;

    /// <summary>The only article in "articles" is a list with one entry.</summary>
    public bool IsList => Repeats || (Children.Count > 0 && Parent is not null && Parent.Name.Length > Name.Length && Parent.Name.StartsWith(Name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The numbers of articles differ from entry to entry. In a list of tiers the same one comes again and again.</summary>
    public bool HasNumbersOfItsOwn => Meaning.IsNumber && !ComesAgain;

    /// <summary>Many of the values in the whole file are the same.</summary>
    public bool ComesAgain => _repeats.Count > 0 && _repeats[0].AreMany;

    /// <summary>All values in the whole file are the same. One alone is not.</summary>
    public bool StaysTheSame => _repeats.Count > 0 && _repeats[0].AreAll;

    /// <summary>False when another value would tell nothing new.</summary>
    public bool WantsText => !HasText || (!HasAmounts && _looks < AmountsToSee) || (MayBeLabel && _labels < LabelsToSee);

    private bool MayBeLabel => Meaning.IsLabel || Meaning.IsMaterial;

    public ListNode Child(string name)
    {
        if (!Children.TryGetValue(name, out var child))
        {
            Children.Add(name, child = new ListNode(name, this));
        }

        return child;
    }

    public void Note(string text)
    {
        HasText = true;
        _looks++;
        _hasWords |= !text.Any(char.IsAsciiDigit);
        HasAmounts = HasAmounts || (_looks <= AmountsToSee && text.Length <= 64 && NumberInText.Find(text) is { Alone: true });
        if (!MayBeLabel || _labels == LabelsToSee)
        {
            return;
        }

        _labels++;
        text = text.Trim();
        text = text.Length > LongestLabel ? text[..LongestLabel] : text;
        var place = 0;
        At(place).Look(0, text);
        for (var around = Parent; around is not null; around = around.Parent)
        {
            At(++place).Look(around.Rows, text);
        }

        SameValues At(int i)
        {
            if (i == _repeats.Count)
            {
                _repeats.Add(new SameValues());
            }

            return _repeats[i];
        }
    }

    /// <summary>Whether the values differ inside of each single entry of a place around this one. Null when no entry has two of them: one value differs from nothing.</summary>
    public bool? DiffersInside(ListNode around)
    {
        var place = 1;
        for (var node = Parent; node is not null && node != around; node = node.Parent)
        {
            place++;
        }

        return place < _repeats.Count && _repeats[place].Compared > 0 ? !_repeats[place].AreMany : null;
    }

    /// <summary>This place and all places inside of it, the outer before the inner ones.</summary>
    public IEnumerable<ListNode> All()
    {
        var waiting = new Stack<ListNode>([this]);
        while (waiting.TryPop(out var node))
        {
            yield return node;
            for (var i = node.Children.Count - 1; i >= 0; i--)
            {
                waiting.Push(node.Children.GetAt(i).Value);
            }
        }
    }

    /// <summary>Compares the values inside of one entry with each other and starts afresh with the next one.</summary>
    private sealed class SameValues
    {
        private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
        private int _entry = -1;
        private int _same;

        /// <summary>How many values had another one before them in the same entry.</summary>
        public int Compared { get; private set; }

        /// <summary>One or two may be mistakes of the file.</summary>
        public bool AreMany => _same * 4 > Compared + 1;

        public bool AreAll => Compared > 0 && _same == Compared;

        public void Look(int entry, string text)
        {
            if (entry != _entry)
            {
                _seen.Clear();
                _entry = entry;
            }

            Compared += _seen.Count > 0 ? 1 : 0;
            _same += _seen.Add(text) ? 0 : 1;
        }
    }
}
