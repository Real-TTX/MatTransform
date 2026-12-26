using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Reading;

/// <summary>Finds the elements that repeat and reads one kind of them, row by row. <see cref="XmlColumns"/> gives the values in them their names.</summary>
internal sealed partial class XmlFileReader : RawReader
{
    private const int DeepestElement = 256;
    private const int Ascii = 20127;
    private const int Latin1 = 28591;

    /// <summary>The encoding of Windows next to each ISO-8859: the same letters, but the euro sign and quotation marks where the other has control characters, which nobody means.</summary>
    private static readonly Dictionary<int, int> WindowsPages = new() { [28592] = 1250, [28595] = 1251, [28597] = 1253, [28599] = 1254, [28605] = 1252 };

    private readonly Stream _stream;
    private readonly Encoding _encoding;
    private readonly NameList _names = new();
    private readonly XmlColumns _columns;

    /// <summary>Line breaks in front of the first element. XML counts from there.</summary>
    private int _linesInFront;

    public XmlFileReader(Stream stream, ReadOptions options)
    {
        _stream = stream;
        TextDecoding.Prepare();
        _encoding = options.Encoding is { } chosen ? TextDecoding.Get(chosen) : FindEncoding(stream);
        var prefixes = new Dictionary<string, string>(StringComparer.Ordinal);
        var all = Look(prefixes).All().ToList();
        if (options.List is null)
        {
            // without articles a list of words, else the only entry there is
            List = (ListChoice.Best(all[0]) ?? all.Find(node => node.Repeats) ?? all.Find(node => node.IsRecord && node != all[0]) ?? all[0]).Path;
        }
        else
        {
            List = options.List.Trim('/');
            if (!all.Exists(node => node.Path == List))
            {
                throw new ReadException(ReadProblem.ListMissing, options.List);
            }
        }

        Lists = [.. all.Where(node => node.IsList || node.IsArticle || node.Path == List).Select(node => new SourceList(node.Path, node.Path, node.Rows))];
        _columns = new XmlColumns(prefixes);
        foreach (var row in Elements())
        {
            _columns.Learn(row);
        }

        _columns.Decide();
    }

    public override IReadOnlyList<string> Names => _names.Names;

    public override IEnumerable<RawRow> Rows() => Elements().Select((element, i) => new RawRow(i + 1, _names.ToCells(NameList.Number(_columns.Values(element)))));

    private IEnumerable<XElement> Elements()
    {
        var target = List!.Split('/');
        using var reader = Open();
        var path = new List<string>();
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
                    yield return Guard(() => (XElement)XNode.ReadFrom(reader));
                    continue;
                }
            }

            Guard(reader.Read);
        }
    }

    /// <summary>Every path in the file, as a tree.</summary>
    /// <param name="prefixes">Takes the prefix of every namespace.</param>
    private ListNode Look(Dictionary<string, string> prefixes)
    {
        using var reader = Open();
        ListNode? root = null;
        var open = new List<(ListNode Node, HashSet<(string Name, string Namespace)> Children)>();
        while (Guard(reader.Read))
        {
            if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA)
            {
                var around = open[reader.Depth - 1].Node;
                if (around.WantsText && Guard(() => reader.Value) is var text && !string.IsNullOrWhiteSpace(text))
                {
                    around.Note(text);
                }
            }

            if (reader.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            if (reader.Depth > DeepestElement)
            {
                throw new ReadException(ReadProblem.Damaged, $"more than {DeepestElement} elements inside each other");
            }

            open.RemoveRange(reader.Depth, open.Count - reader.Depth);
            prefixes.TryAdd(reader.NamespaceURI, reader.Prefix);
            var node = open.Count == 0 ? root = new ListNode(reader.LocalName, null) : open[^1].Node.Child(reader.LocalName);
            node.Rows++;

            // a link and an atom:link are two things
            node.Repeats |= open.Count > 0 && !open[^1].Children.Add((reader.LocalName, reader.NamespaceURI));
            open.Add((node, []));
            while (reader.MoveToNextAttribute())
            {
                if (XmlColumns.IsAttribute(reader.LocalName, reader.NamespaceURI))
                {
                    var attribute = node.Child($"@{reader.LocalName}");
                    attribute.Rows++;
                    if (attribute.WantsText && !string.IsNullOrWhiteSpace(reader.Value))
                    {
                        attribute.Note(reader.Value);
                    }
                }
            }
        }

        return root!;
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
        var text = TextDecoding.Open(_stream, _encoding);
        var lines = 0;

        // the scripts of a shop may send empty lines or a second byte order mark first
        while (text.Peek() is '\uFEFF' or ' ' or '\t' or '\r' or '\n')
        {
            lines += text.Read() == '\n' ? 1 : 0;
        }

        _linesInFront = lines;
        return Guard(() => XmlReader.Create(text, settings));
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
        if (declared.Length == 0 || declared.StartsWith("utf", StringComparison.Ordinal) || declared.StartsWith("ucs", StringComparison.Ordinal))
        {
            return TextDecoding.Get(facts.Encoding);
        }

        try
        {
            var encoding = Encoding.GetEncoding(declared);
            if (encoding.CodePage is Ascii or Latin1)
            {
                return TextDecoding.Get(facts.Encoding);
            }

            return WindowsPages.TryGetValue(encoding.CodePage, out var windows) && HasControlCharacters(stream) ? Encoding.GetEncoding(windows) : encoding;
        }
        catch (ArgumentException)
        {
            return TextDecoding.Get(facts.Encoding);
        }
    }

    /// <summary>The bytes 80 to 9F, as ISO-8859 reads them.</summary>
    private static bool HasControlCharacters(Stream stream)
    {
        stream.Position = 0;
        var buffer = new byte[64 * 1024];
        while (stream.Read(buffer) is var read and > 0)
        {
            if (buffer.AsSpan(0, read).ContainsAnyInRange((byte)0x80, (byte)0x9F))
            {
                return true;
            }
        }

        return false;
    }

    private T Guard<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (XmlException e)
        {
            throw new ReadException(ReadProblem.Damaged, e.LineNumber > 0 ? $"line {e.LineNumber + _linesInFront}" : e.Message, e);
        }
    }

    [GeneratedRegex("""^\s*<\?xml[^>]*\bencoding\s*=\s*["']([^"']+)["']""", RegexOptions.CultureInvariant)]
    private static partial Regex Declaration();
}
