using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Reading;

/// <summary>
/// Finds the elements that repeat and reads one kind of them, row by row. Attributes become columns with an @ in front: <c>@id</c> for the row itself,
/// <c>price@currency</c> for a value in it. When an attribute tells several elements of the same name apart, it is part of the name: <c>price (net)</c> and <c>price (gross)</c>.
/// An element with further elements inside keeps them as text.
/// </summary>
internal sealed partial class XmlFileReader : RawReader
{
    private const string OwnText = "Value";
    private const int DeepestElement = 256;
    private const int MostKinds = 200;
    private const int LongestKind = 60;
    private const string InstanceNamespace = "http://www.w3.org/2001/XMLSchema-instance";

    /// <summary>Attributes that say what an element is, even in a file with a single article. An address or a number of a picture does not.</summary>
    private static readonly HashSet<string> Telling = new(StringComparer.OrdinalIgnoreCase) { "type", "kind", "name", "lang", "currency", "cur", "unit", "usage", "class", "key", "qualifier", "typ", "art", "sprache", "waehrung", "einheit" };

    private readonly Stream _stream;
    private readonly Encoding _encoding;
    private readonly NameList _names = new();
    private readonly Dictionary<string, Seen> _children;

    public XmlFileReader(Stream stream, ReadOptions options)
    {
        _stream = stream;
        TextDecoding.Prepare();
        _encoding = options.Encoding is { } chosen ? TextDecoding.Get(chosen) : FindEncoding(stream);
        var paths = Look();
        if (options.List is null)
        {
            List = Best(paths).Path;
        }
        else
        {
            List = options.List.Trim('/');
            if (!paths.Exists(path => path.Path == List))
            {
                throw new ReadException(ReadProblem.ListMissing, options.List);
            }
        }

        Lists = [.. paths.Where(path => path.Repeats || path.Path == List).Select(path => new SourceList(path.Path, path.Path, path.Count))];
        _children = paths.Where(path => path.Parent?.Path == List).ToDictionary(path => path.Name, StringComparer.Ordinal);
    }

    public override IReadOnlyList<string> Names => _names.Names;

    public override IEnumerable<RawRow> Rows()
    {
        var target = List!.Split('/');
        using var reader = Open();
        var path = new List<string>();
        var number = 0;
        Guard(reader.Read);
        while (!reader.EOF)
        {
            if (reader.NodeType == XmlNodeType.Element)
            {
                path.RemoveRange(reader.Depth, path.Count - reader.Depth);
                path.Add(reader.LocalName);
                if (path.Count == target.Length && path.SequenceEqual(target, StringComparer.Ordinal))
                {
                    // leaves the reader on the node behind the element
                    var element = Guard(() => (XElement)XNode.ReadFrom(reader));
                    yield return new RawRow(++number, _names.ToCells(NameList.Number(Pairs(element))));
                    continue;
                }
            }

            Guard(reader.Read);
        }
    }

    /// <summary>The list with the articles, else a list of words, else the only entry there is.</summary>
    private static Seen Best(List<Seen> paths)
    {
        var records = paths.Where(path => path.Record && (path.Repeats || path.IsAlone)).ToList();
        var candidates = records.ConvertAll(path => new ListCandidate(path.Path, path.Count, path.Attributes.Count + paths.Count(child => child.Parent == path && !child.HasElements), Outer(path)?.Path));
        return ListChoice.Best(candidates) is { } best
            ? paths.Find(path => path.Path == best.Path)!
            : paths.Find(path => path.Repeats) ?? paths.Find(path => path is { Record: true, Parent: not null }) ?? paths[0];

        Seen? Outer(Seen path)
        {
            var outer = path.Parent;
            while (outer is not null && !records.Contains(outer))
            {
                outer = outer.Parent;
            }

            return outer;
        }
    }

    /// <summary>Every path in the file in the order in which it turns up, the outer before the inner ones.</summary>
    private List<Seen> Look()
    {
        using var reader = Open();
        var found = new Dictionary<string, Seen>(StringComparer.Ordinal);
        var order = new List<Seen>();
        var open = new List<Level>();
        while (Guard(reader.Read))
        {
            if (reader.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            if (reader.Depth > DeepestElement)
            {
                throw new ReadException(ReadProblem.Damaged, $"more than {DeepestElement} elements inside each other");
            }

            open.RemoveRange(reader.Depth, open.Count - reader.Depth);
            var parent = open.Count == 0 ? null : open[^1];
            var path = parent is null ? reader.LocalName : $"{parent.Element.Path}/{reader.LocalName}";
            if (!found.TryGetValue(path, out var seen))
            {
                found.Add(path, seen = new Seen(path, reader.LocalName, parent?.Element));
                order.Add(seen);
            }

            seen.Count++;
            seen.Prefixes.TryAdd(reader.NamespaceURI, reader.Prefix);
            if (parent is not null)
            {
                parent.Element.HasElements = parent.Element.Record = true;

                // a link and an atom:link are two things
                seen.Repeats |= !(parent.Children ??= []).Add((reader.LocalName, reader.NamespaceURI));
            }

            LookAtAttributes(reader, seen, parent);
            open.Add(new Level(seen));
        }

        return order;
    }

    /// <summary>Finds out whether one attribute, or all of them together, tells the elements of the same name inside of one row apart.</summary>
    private static void LookAtAttributes(XmlReader reader, Seen seen, Level? parent)
    {
        if (!reader.HasAttributes)
        {
            return;
        }

        var all = new StringBuilder();
        while (reader.MoveToNextAttribute())
        {
            if (reader.Prefix == "xmlns" || reader.Name == "xmlns" || reader.NamespaceURI == InstanceNamespace)
            {
                continue;
            }

            seen.Record = true;
            Note(reader.LocalName, reader.Value);
            all.Append(all.Length == 0 ? string.Empty : ", ").Append(reader.Value.Trim());
        }

        reader.MoveToElement();
        if (all.Length > 0 && parent is not null)
        {
            Note(Kinds.All, all.ToString());
        }

        void Note(string attribute, string value)
        {
            if (!seen.Attributes.TryGetValue(attribute, out var kinds) && attribute != Kinds.All)
            {
                seen.Attributes.Add(attribute, kinds = new Kinds());
            }

            kinds ??= seen.Together;
            if (parent is null || kinds.Useless)
            {
                return;
            }

            kinds.Count++;
            kinds.Values.Add(value.Trim());
            kinds.Useless = kinds.Values.Count > MostKinds || value.Length > LongestKind || string.IsNullOrWhiteSpace(value) || !(parent.Values ??= []).Add((seen.Name, attribute, value.Trim()));
        }
    }

    private IEnumerable<KeyValuePair<string, Value>> Pairs(XElement element)
    {
        foreach (var pair in Attributes(element, "@", without: null))
        {
            yield return pair;
        }

        var count = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var child in element.Elements())
        {
            var known = _children[child.Name.LocalName];
            var prefix = known.Prefixes.Count > 1 ? known.Prefixes[child.Name.NamespaceName] : string.Empty;
            var name = prefix.Length == 0 ? known.Name : $"{prefix}:{known.Name}";
            var kind = known.Repeats ? known.Kind : null;
            if (kind is not null && Kind(child, kind) is { Length: > 0 } text)
            {
                name = $"{name} ({text})";
            }
            else
            {
                kind = null;
            }

            // the second picture is image_2, and its attribute image_2@size
            var number = count[name] = count.GetValueOrDefault(name) + 1;
            name = number == 1 ? name : $"{name}_{number}";
            yield return KeyValuePair.Create(name, Value.Of(child.HasElements ? Markup(child) : child.Value));
            foreach (var pair in Attributes(child, name + "@", without: kind))
            {
                yield return pair;
            }
        }

        var own = string.Concat(element.Nodes().OfType<XText>().Select(text => text.Value));
        if (!string.IsNullOrWhiteSpace(own))
        {
            yield return KeyValuePair.Create(OwnText, Value.Of(own));
        }
    }

    private static string? Kind(XElement element, string attribute) => attribute == Kinds.All
        ? string.Join(", ", Visible(element).Select(each => each.Value.Trim()))
        : Visible(element).FirstOrDefault(each => each.Name.LocalName == attribute)?.Value.Trim();

    private static IEnumerable<KeyValuePair<string, Value>> Attributes(XElement element, string prefix, string? without) => without == Kinds.All
        ? []
        : Visible(element).Where(attribute => attribute.Name.LocalName != without).Select(attribute => KeyValuePair.Create(prefix + attribute.Name.LocalName, Value.Of(attribute.Value)));

    private static IEnumerable<XAttribute> Visible(XElement element) => element.Attributes().Where(attribute => !attribute.IsNamespaceDeclaration && attribute.Name.NamespaceName != InstanceNamespace);

    /// <summary>What stands in the element with its tags. Line breaks between them belong to the file and not to the text, but the blank in "&lt;b>rot&lt;/b> &lt;i>matt&lt;/i>" counts.</summary>
    private static string Markup(XElement element)
    {
        var hasText = element.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value));
        return string.Concat(element.Nodes().Select(node => node is XText text && string.IsNullOrWhiteSpace(text.Value)
            ? hasText || !text.Value.Contains('\n', StringComparison.Ordinal) ? " " : string.Empty
            : node is XElement { HasElements: true } inner && !inner.HasAttributes ? $"<{inner.Name.LocalName}>{Markup(inner)}</{inner.Name.LocalName}>"
            : node.ToString(SaveOptions.DisableFormatting)));
    }

    private XmlReader Open()
    {
        var settings = new XmlReaderSettings
        {
            // a document type is skipped and never followed: no foreign files, no entities that blow up
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
        };
        return Guard(() => XmlReader.Create(TextDecoding.Open(_stream, _encoding), settings));
    }

    /// <summary>
    /// The first line says how the file is written, and often it lies: programs write utf-16 above UTF-8, ISO-8859-1 above Windows characters, and editors save a file anew without
    /// changing the line. So the bytes count first, and the line only where they leave a choice.
    /// </summary>
    private static Encoding FindEncoding(Stream stream)
    {
        var facts = TextDecoding.Examine(stream);
        if (facts.HasMark || facts.Encoding is TextEncoding.Utf16 or TextEncoding.Utf16BigEndian || facts is { Encoding: TextEncoding.Utf8, Multibyte: > 0 })
        {
            return TextDecoding.Get(facts.Encoding);
        }

        stream.Position = 0;
        var start = new byte[200];
        var read = stream.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
        var declared = Declaration().Match(Encoding.ASCII.GetString(start, 0, read)).Groups[1].Value.ToLowerInvariant();

        // what is written as Latin 1 is Windows-1252 in truth, else the euro sign would be a control character
        if (declared is "" or "iso-8859-1" or "latin1" or "us-ascii" or "ascii" or "ansi" || declared.StartsWith("utf", StringComparison.Ordinal) || declared.StartsWith("ucs", StringComparison.Ordinal))
        {
            return TextDecoding.Get(facts.Encoding);
        }

        try
        {
            return Encoding.GetEncoding(declared);
        }
        catch (ArgumentException)
        {
            return TextDecoding.Get(facts.Encoding);
        }
    }

    private static T Guard<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (XmlException e)
        {
            throw new ReadException(ReadProblem.Damaged, e.LineNumber > 0 ? $"line {e.LineNumber}" : e.Message, e);
        }
    }

    [GeneratedRegex("""^\s*<\?xml[^>]*\bencoding\s*=\s*["']([^"']+)["']""", RegexOptions.CultureInvariant)]
    private static partial Regex Declaration();

    /// <summary>An element that is open at the moment.</summary>
    private sealed class Level(Seen element)
    {
        public Seen Element { get; } = element;

        public HashSet<(string Name, string Namespace)>? Children { get; set; }

        /// <summary>The attributes of the children.</summary>
        public HashSet<(string Name, string Attribute, string Value)>? Values { get; set; }
    }

    /// <summary>The values of an attribute in all elements of the same path.</summary>
    private sealed class Kinds
    {
        /// <summary>All attributes of an element together. No attribute can have this name.</summary>
        public const string All = "*";

        public HashSet<string> Values { get; } = new(StringComparer.Ordinal);

        public int Count { get; set; }

        /// <summary>Two elements inside of one row have the same value, or there are too many of them.</summary>
        public bool Useless { get; set; }

        /// <summary>The same few values come again and again, so they are kinds and not addresses of pictures.</summary>
        public bool TellsApart(string attribute) => !Useless && Values.Count > 1 && (Values.Count * 3 <= Count * 2 || Telling.Contains(attribute));
    }

    private sealed class Seen(string path, string name, Seen? parent)
    {
        public string Path { get; } = path;

        public string Name { get; } = name;

        public Seen? Parent { get; } = parent;

        public int Count { get; set; }

        /// <summary>At least twice inside the same parent.</summary>
        public bool Repeats { get; set; }

        /// <summary>Has elements or attributes and not just a word.</summary>
        public bool Record { get; set; }

        public bool HasElements { get; set; }

        /// <summary>The prefix of every namespace the name occurs in.</summary>
        public Dictionary<string, string> Prefixes { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, Kinds> Attributes { get; } = new(StringComparer.Ordinal);

        public Kinds Together { get; } = new();

        /// <summary>The only article in a list: articles/article.</summary>
        public bool IsAlone => !Repeats && Parent is not null && Parent.Name.Length > Name.Length && Parent.Name.StartsWith(Name, StringComparison.OrdinalIgnoreCase);

        /// <summary>The attribute that tells the elements inside of one row apart, null when none does.</summary>
        public string? Kind => Attributes.FirstOrDefault(attribute => attribute.Value.TellsApart(attribute.Key)).Key ?? (Together.TellsApart(Kinds.All) ? Kinds.All : null);
    }
}
