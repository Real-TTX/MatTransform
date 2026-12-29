using System.Text.RegularExpressions;
using System.Xml.Linq;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Reading;

/// <summary>
/// Turns the element of a row into names and values. Attributes become columns with an @ in front: <c>@id</c> for the row itself, <c>price@currency</c> for a value in it.
/// When elements of the same name occur in one row, the attribute that tells them apart is part of the name: <c>price (net)</c> and <c>price (gross)</c>. The elements inside of
/// another one are named the same way, <c>size / width</c>, unless they only format a text.
/// </summary>
/// <param name="prefixes">The prefix of every namespace in the file.</param>
internal sealed partial class XmlColumns(IReadOnlyDictionary<string, string> prefixes)
{
    private const string OwnText = "Value";
    private const string InstanceNamespace = "http://www.w3.org/2001/XMLSchema-instance";

    private static readonly List<(string Name, string Value)> None = [];

    /// <summary>Tags that belong to a text and hold no value.</summary>
    private static readonly HashSet<string> OfTexts = new(["p", "br", "div", "span", "ul", "ol", "li", "strong", "em", "h1", "h2", "h3", "h4", "h5", "h6", "table", "sub", "sup", "font"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> OfWords = new(["b", "i", "u"], StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<XName, Kinds> _kinds = [];

    private int Width => _kinds.Values.Aggregate(0, (sum, kinds) => Math.Min(sum + kinds.Width, ValuesInside.TooMany));

    /// <summary>Every row has to be seen once before the first one gets its names.</summary>
    public void Learn(XElement row)
    {
        foreach (var elements in row.Elements().GroupBy(element => element.Name))
        {
            if (!_kinds.TryGetValue(elements.Key, out var kinds))
            {
                _kinds.Add(elements.Key, kinds = new Kinds(elements.Key.LocalName, prefixes));
            }

            kinds.Learn([.. elements]);
        }
    }

    public void Decide()
    {
        // a link and an atom:link are two things
        foreach (var same in _kinds.GroupBy(kinds => kinds.Key.LocalName).Where(same => same.Skip(1).Any()))
        {
            foreach (var (name, kinds) in same)
            {
                kinds.Name = prefixes.GetValueOrDefault(name.NamespaceName) is { Length: > 0 } prefix ? $"{prefix}:{name.LocalName}" : name.LocalName;
            }
        }

        foreach (var kinds in _kinds.Values)
        {
            kinds.Decide();
        }
    }

    public List<KeyValuePair<string, Value>> Values(XElement row)
    {
        var values = Attributes(row).ConvertAll(attribute => KeyValuePair.Create($"@{attribute.Name}", Value.Of(attribute.Value)));
        AddInside(values, row, string.Empty);
        var own = OwnTextOf(row);
        if (!string.IsNullOrWhiteSpace(own))
        {
            values.Add(KeyValuePair.Create(OwnText, Value.Of(own)));
        }

        return values;
    }

    /// <param name="outer">The name of the column around them, empty for the row itself.</param>
    private void AddInside(List<KeyValuePair<string, Value>> values, XElement row, string outer)
    {
        var count = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var element in row.Elements())
        {
            var kinds = _kinds[element.Name];
            var (kind, others) = kinds.Of(element);
            var name = kind.Length == 0 ? kinds.Name : $"{kinds.Name} ({kind})";
            name = outer.Length == 0 ? name : ValuesInside.Name(outer, name);

            // the second picture is image_2, and its attribute image_2@size
            var number = count[name] = count.GetValueOrDefault(name) + 1;
            name = ValuesInside.Name(name, number);
            if (kinds.Inside is { } inside && element.HasElements)
            {
                inside.AddInside(values, element, name);
            }
            else if (kinds.Inside is null || !string.IsNullOrWhiteSpace(element.Value))
            {
                values.Add(KeyValuePair.Create(name, kinds.IsAll ? Value.Of(kind) : !element.HasElements ? Value.Of(element.Value) : kinds.IsText ? Value.Of(Markup(element)) : Value.OfError(Markup(element))));
            }

            values.AddRange(others.Select(attribute => KeyValuePair.Create($"{name}@{attribute.Name}", Value.Of(attribute.Value))));
        }
    }

    private static string OwnTextOf(XElement element) => string.Concat(element.Nodes().OfType<XText>().Select(text => text.Value));

    /// <summary>"Rohr &lt;b>blank&lt;/b>" and a description with paragraphs are one text.</summary>
    private static bool IsFormatted(XElement element) => element.Elements().Any(inner => OfTexts.Contains(inner.Name.LocalName))
        || element.Elements().All(inner => OfWords.Contains(inner.Name.LocalName)) || !string.IsNullOrWhiteSpace(OwnTextOf(element));

    /// <summary>Without what only belongs to the file: namespaces and xsi:type.</summary>
    public static bool IsAttribute(string name, string space) => name != "xmlns" && space is not ("http://www.w3.org/2000/xmlns/" or InstanceNamespace);

    private static List<(string Name, string Value)> Attributes(XElement element) =>
        element.HasAttributes ? [.. element.Attributes().Where(attribute => IsAttribute(attribute.Name.LocalName, attribute.Name.NamespaceName)).Select(attribute => (attribute.Name.LocalName, attribute.Value))] : None;

    /// <summary>What stands in the element with its tags, as if there were no namespaces. Line breaks between them belong to the file and not to the text, but the blank in "&lt;b>rot&lt;/b> &lt;i>matt&lt;/i>" counts.</summary>
    private static string Markup(XElement element)
    {
        foreach (var inner in element.Descendants())
        {
            var attributes = inner.Attributes().Where(attribute => !attribute.IsNamespaceDeclaration)
                .Select(attribute => attribute.Name.Namespace == XNamespace.Xml ? attribute : new XAttribute(attribute.Name.LocalName, attribute.Value)).DistinctBy(attribute => attribute.Name).ToList();
            inner.Name = inner.Name.LocalName;
            inner.ReplaceAttributes(attributes);
        }

        return Inside(element);

        static string Inside(XElement element)
        {
            var hasText = element.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value));
            return string.Concat(element.Nodes().Select(node => node is XText text && string.IsNullOrWhiteSpace(text.Value)
                ? hasText || !text.Value.Contains('\n', StringComparison.Ordinal) ? " " : string.Empty
                : node is XElement { HasElements: true } inner && !inner.HasAttributes ? $"<{inner.Name.LocalName}>{Inside(inner)}</{inner.Name.LocalName}>"
                : node.ToString(SaveOptions.DisableFormatting)));
        }
    }

    /// <summary>All elements of one name in the rows, and the attributes that tell them apart.</summary>
    private sealed class Kinds(string name, IReadOnlyDictionary<string, string> prefixes)
    {
        /// <summary>So many different ones are enough to see what the attributes are about.</summary>
        private const int MostSets = 2000;

        /// <summary>What kind of price it is. Two of them must never share a column.</summary>
        private static readonly HashSet<string> OfPrices = new(["type", "kind", "typ", "art", "price_type", "qualifier", "usage", "currency", "cur", "waehrung"], StringComparer.OrdinalIgnoreCase);

        private readonly OrderedDictionary<string, Attribute> _attributes = new(StringComparer.Ordinal);

        /// <summary>The attributes of the elements, each combination once.</summary>
        private readonly Dictionary<string, List<(string Name, string Value)>> _sets = new(StringComparer.Ordinal);
        private readonly HashSet<string> _telling = new(StringComparer.Ordinal);
        private Attribute? _together;
        private XmlColumns? _inside;
        private int _longest;
        private bool _hasContent;
        private int _count;

        /// <summary>How often there was one more of them in a row.</summary>
        private int _more;

        public string Name { get; set; } = name;

        /// <summary>The elements inside only format it.</summary>
        public bool IsText { get; private set; }

        /// <summary>The columns of what is inside. Null when there is nothing, or too much of it.</summary>
        public XmlColumns? Inside { get; private set; }

        /// <summary>How many columns come out of it, without the ones of the attributes.</summary>
        public int Width { get; private set; }

        /// <summary>The kind is all the element says: &lt;flag type="new"/>.</summary>
        public bool IsAll { get; private set; }

        public void Learn(List<XElement> elements)
        {
            _longest = Math.Max(_longest, elements.Count);
            foreach (var element in elements.Where(element => element.HasElements))
            {
                IsText = IsText || IsFormatted(element);
                if (!IsText)
                {
                    _inside ??= new XmlColumns(prefixes);
                    _inside.Learn(element);
                }
            }

            _hasContent = _hasContent || elements.Exists(element => element.HasElements || !string.IsNullOrWhiteSpace(element.Value));
            var sets = elements.ConvertAll(Attributes);
            foreach (var set in sets)
            {
                set.ForEach(attribute => _attributes.TryAdd(attribute.Name, new Attribute(attribute.Name) { Missing = _count, Repeated = _more }));
                if (_sets.Count < MostSets)
                {
                    _sets.TryAdd(string.Join('\n', set), set);
                }
            }

            if (_attributes.Count > 0)
            {
                foreach (var (name, attribute) in _attributes)
                {
                    attribute.Learn(sets.ConvertAll(set => set.Find(each => each.Name == name).Value));
                }

                _together ??= new Attribute(null) { Missing = _count, Repeated = _more };
                _together.Learn(sets.ConvertAll(set => string.Join(", ", set.Where(each => _attributes[each.Name].IsPart).Select(each => each.Value.Trim()))));
            }

            _count += elements.Count;
            _more += elements.Count - 1;
        }

        public void Decide()
        {
            TellApart();
            _inside?.Decide();
            var entries = Math.Max(_longest, _telling.Count == 0 ? 1 : _sets.Values.Select(Kind).Distinct(StringComparer.OrdinalIgnoreCase).Count());
            var each = IsText ? 1 : _inside?.Width ?? 1;
            Inside = !IsText && ValuesInside.Fit(entries, each) ? _inside : null;
            Width = Inside is not null ? entries * each : ValuesInside.Fit(entries, 1) ? entries : ValuesInside.TooMany;
        }

        private void TellApart()
        {
            if (_more == 0 || Choose() is not { } best)
            {
                return;
            }

            _telling.UnionWith(best.Name is { } single ? [single] : _attributes.Where(attribute => attribute.Value.IsPart).Select(attribute => attribute.Key));
            if (ValueName.Of(Name).IsPrice || _attributes.Keys.Any(attribute => ValueName.Of(attribute).IsPrice))
            {
                // a column never holds two kinds of price
                foreach (var kind in _attributes.Keys.Where(OfPrices.Contains).Where(kind => _sets.Values.GroupBy(Kind).Any(column => HasSeveral(column, kind))))
                {
                    _telling.Add(kind);
                }
            }

            IsAll = !_hasContent && _attributes.Keys.All(_telling.Contains);

            static bool HasSeveral(IEnumerable<List<(string Name, string Value)>> column, string kind) =>
                column.Select(set => set.Find(attribute => attribute.Name == kind).Value?.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Skip(1).Any();
        }

        /// <summary>The kind of an element and the attributes that are not part of it.</summary>
        public (string Kind, IEnumerable<(string Name, string Value)> Others) Of(XElement element)
        {
            var set = Attributes(element);
            return (Kind(set), set.Where(attribute => !_telling.Contains(attribute.Name) || (Shown(attribute) is null && !string.IsNullOrWhiteSpace(attribute.Value))));
        }

        private string Kind(List<(string Name, string Value)> set) => string.Join(", ", set.Where(attribute => _telling.Contains(attribute.Name)).Select(Shown).Where(text => text is not null));

        private string? Shown((string Name, string Value) attribute) => _attributes[attribute.Name].Shown(attribute.Value);

        /// <summary>
        /// The attribute that says what the element is, else one with a few values that come again and again, else all of them together. A value that comes twice in one row is only
        /// good enough when nothing else is, and a mere position comes last.
        /// </summary>
        private Attribute? Choose()
        {
            var good = _attributes.Values.Where(attribute => attribute.TellsApart).ToList();
            var unique = good.FindAll(attribute => attribute.Repeated == 0);
            return unique.Where(attribute => attribute.Rank >= 0).OrderBy(attribute => attribute.HasFew ? 0 : 1).ThenBy(attribute => attribute.Rank).FirstOrDefault()
                ?? unique.Where(attribute => !attribute.IsPosition).OrderBy(attribute => attribute.HoldsWords ? 0 : 1).ThenBy(attribute => attribute.Count).FirstOrDefault()
                ?? (_together is { TellsApart: true, Repeated: 0 } ? _together : null)
                ?? good.Where(attribute => attribute.Rank >= 0 && attribute.OftenAlone).MinBy(attribute => attribute.Repeated)
                ?? unique.FirstOrDefault();
        }
    }

    /// <summary>The values of one attribute, or of all of them together, which has no name.</summary>
    private sealed partial class Attribute(string? name)
    {
        private const int MostNames = 200;
        private const int LongestName = 60;
        private const int MostValues = 2000;

        /// <summary>Attributes that say what an element is, the clearest first.</summary>
        private static readonly string[] Telling = ["name", "key", "type", "typ", "kind", "art", "price_type", "qualifier", "usage", "class", "lang", "sprache", "currency", "cur", "waehrung", "unit", "einheit"];
        private static readonly HashSet<string> Positions = new(["id", "nummer", "pos", "position", "sort", "order", "index", "idx", "seq", "sequence", "rank"], StringComparer.Ordinal);

        /// <summary>What the element is about cannot be its name as well.</summary>
        private static readonly HashSet<string> Amounts = new(["amount", "betrag", "value", "wert", "stock", "bestand"], StringComparer.Ordinal);

        private readonly Dictionary<string, Seen> _values = new(StringComparer.OrdinalIgnoreCase);
        private readonly bool _isAmount = name is not null && (ValueName.Of(name).IsPrice || ColumnName.Of(name).Words.Any(Amounts.Contains));
        private HashSet<string>? _names;
        private int _count;
        private int _files;

        /// <summary>The same value twice in a row, without those where it is missing.</summary>
        private int _same;

        public string? Name { get; } = name;

        /// <summary>How many elements do not have it.</summary>
        public int Missing { get; set; }

        /// <summary>How often a row has the same value once more. A missing one counts as a value.</summary>
        public int Repeated { get; set; }

        /// <summary>The place in the list of those that say what an element is, -1 for all others.</summary>
        public int Rank { get; } = Array.IndexOf(Telling, name?.ToLowerInvariant().Replace('-', '_'));

        public bool IsPosition { get; } = name is not null && ColumnName.Of(name).Words.Any(Positions.Contains);

        /// <summary>Has a say when all attributes together make the name.</summary>
        public bool IsPart => !IsPosition && !_isAmount;

        public int Count => _values.Count;

        /// <summary>The same values come again and again, so they are kinds and not the numbers of pictures.</summary>
        public bool HasFew => _values.Count * 3 <= _count * 2;

        public bool HoldsWords => _values.Values.Any(value => char.IsLetter(value.Text[0]));

        /// <summary>Most rows have the value once and only some have a second one.</summary>
        public bool OftenAlone => _same * 2 < _count;

        public bool TellsApart => !_isAmount && _files * 2 < _count && Count + (Missing > 0 ? 1 : 0) > 1 && (Rank >= 0 ? HasFew || Count <= MostNames : HasFew && Count <= MostNames);

        /// <param name="texts">The values of the elements in one row.</param>
        public void Learn(IReadOnlyCollection<string?> texts)
        {
            var missing = 0;
            var row = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var text in texts.Select(text => text?.Trim()))
            {
                if (string.IsNullOrEmpty(text) || text.Length > LongestName)
                {
                    missing++;
                    continue;
                }

                _same += row.Add(text) ? 0 : 1;
                if (!_values.TryGetValue(text, out var seen))
                {
                    if (_values.Count == MostValues)
                    {
                        continue;
                    }

                    _values.Add(text, seen = new Seen(text, IsFile: File().IsMatch(text)));
                }

                seen.Count++;
                _count++;
                _files += seen.IsFile ? 1 : 0;
            }

            Missing += missing;
            Repeated += Math.Max(0, missing - 1) + texts.Count - missing - row.Count;
        }

        /// <summary>The value as it stands in the name of the column. Null when it is too long, or too rare among too many.</summary>
        public string? Shown(string value)
        {
            _names ??= [.. _values.Values.OrderByDescending(seen => seen.Count).Take(MostNames).Select(seen => seen.Text)];
            return _values.TryGetValue(value.Trim(), out var seen) && _names.Contains(seen.Text) ? seen.Text : null;
        }

        /// <summary>An address, or something with an ending like .jpg.</summary>
        [GeneratedRegex(@"://|\\|^/|\.[A-Za-z][A-Za-z0-9]{1,4}$", RegexOptions.CultureInvariant)]
        private static partial Regex File();

        /// <param name="Text">As it was written the first time.</param>
        private sealed record Seen(string Text, bool IsFile)
        {
            public int Count { get; set; }
        }
    }
}
