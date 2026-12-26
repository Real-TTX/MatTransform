using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Reading;

/// <summary>
/// Finds the lists inside a JSON file and reads one of them. A path leads through the names, <c>catalog/items</c>, and skips the lists on the way:
/// the items of all catalogs are one list. The file is held in memory as a whole.
/// </summary>
internal sealed class JsonFileReader : RawReader, IDisposable
{
    private static readonly JsonDocumentOptions Tolerant = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = 256 };
    private const string SingleValue = "Value";

    private readonly JsonDocument _document;
    private readonly NameList _names = new();
    private readonly bool _rowsAreLists;

    public JsonFileReader(Stream stream, ReadOptions options)
    {
        _document = Parse(stream, options.Encoding);
        var found = new Dictionary<string, Found>(StringComparer.Ordinal);
        var order = new List<string>();
        Look(_document.RootElement, string.Empty, null, found, order);
        var lists = order.ConvertAll(path => (Path: path, List: found[path]));

        Lists = [.. lists.Where(list => list.List.Rows > 0).Select(list => new SourceList(list.Path, list.Path, list.List.Rows))];
        if (options.List is null)
        {
            var candidates = lists.Where(list => list.List.Records).Select(list => new ListCandidate(list.Path, list.List.Rows, list.List.Fields.Count, list.List.Outer)).ToList();

            // a single article without any list is one row
            List = ListChoice.Best(candidates)?.Path ?? lists.Find(list => list.List.Rows > 0).Path ?? string.Empty;
        }
        else
        {
            List = options.List.Trim('/');
        }

        using var rows = Items(_document.RootElement, List, isRoot: true).GetEnumerator();
        if (rows.MoveNext())
        {
            _rowsAreLists = rows.Current.ValueKind == JsonValueKind.Array;
        }
        else if (options.List is not null && !found.ContainsKey(List))
        {
            throw new ReadException(ReadProblem.ListMissing, options.List);
        }
    }

    public override IReadOnlyList<string>? Names => _rowsAreLists ? null : _names.Names;

    public void Dispose() => _document.Dispose();

    public override IEnumerable<RawRow> Rows()
    {
        var number = 0;
        foreach (var item in Items(_document.RootElement, List!, isRoot: true))
        {
            number++;
            yield return new RawRow(number, _rowsAreLists && item.ValueKind == JsonValueKind.Array ? [.. item.EnumerateArray().Select(ToValue)] : _names.ToCells(NameList.Number(Pairs(item))));
        }
    }

    private static JsonDocument Parse(Stream stream, TextEncoding? chosen)
    {
        var facts = TextDecoding.Examine(stream);
        var encoding = chosen ?? facts.Encoding;
        try
        {
            if (encoding == TextEncoding.Utf8 && facts.DamagedUtf8 == 0)
            {
                stream.Position = 0;
                return JsonDocument.Parse(stream, Tolerant);
            }

            using var reader = TextDecoding.Open(stream, TextDecoding.Get(encoding));
            return JsonDocument.Parse(reader.ReadToEnd(), Tolerant);
        }
        catch (JsonException e)
        {
            throw new ReadException(ReadProblem.Damaged, e.LineNumber is { } line ? $"line {line + 1}" : e.Message, e);
        }
    }

    /// <summary>All lists in the order of the file, the outer before the inner ones.</summary>
    /// <param name="outer">The path of the list around the element.</param>
    private static void Look(JsonElement element, string path, string? outer, Dictionary<string, Found> found, List<string> order)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                var name = Name(property);
                if (property.Value.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array) && outer == path)
                {
                    found[path].Fields.Add(name);
                }

                Look(property.Value, path.Length == 0 ? name : $"{path}/{name}", outer, found, order);
            }

            return;
        }

        if (element.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        if (!found.TryGetValue(path, out var list))
        {
            found.Add(path, list = new Found(outer));
            order.Add(path);
        }

        foreach (var item in element.EnumerateArray())
        {
            list.Rows++;
            if (item.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
            {
                list.Records = true;
            }

            if (item.ValueKind == JsonValueKind.Object)
            {
                Look(item, path, path, found, order);
            }
        }
    }

    private static IEnumerable<JsonElement> Items(JsonElement element, string path, bool isRoot = false)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                if (path.Length == 0)
                {
                    yield return item;
                }
                else
                {
                    foreach (var inner in Items(item, path))
                    {
                        yield return inner;
                    }
                }
            }

            yield break;
        }

        if (path.Length == 0)
        {
            // programs that turn XML into JSON write a list with one entry as the entry itself
            if (element.ValueKind == JsonValueKind.Object || (!isRoot && element.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)))
            {
                yield return element;
            }

            yield break;
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            yield break;
        }

        foreach (var property in element.EnumerateObject())
        {
            // names may contain a slash themselves, so the path is compared and not cut
            var name = Name(property);
            if (path.StartsWith(name, StringComparison.Ordinal) && (path.Length == name.Length || path[name.Length] == '/'))
            {
                foreach (var inner in Items(property.Value, path.Length == name.Length ? string.Empty : path[(name.Length + 1)..]))
                {
                    yield return inner;
                }
            }
        }
    }

    private static IEnumerable<KeyValuePair<string, Value>> Pairs(JsonElement item) => item.ValueKind == JsonValueKind.Object
        ? item.EnumerateObject().Select(property => KeyValuePair.Create(Name(property), ToValue(property.Value)))
        : [KeyValuePair.Create(SingleValue, ToValue(item))];

    private static Value ToValue(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => Value.Of(Text(element)),
        JsonValueKind.Number => element.TryGetDecimal(out var number) ? Value.Of(number) : Value.Of(element.GetRawText()),
        JsonValueKind.True => Value.Of(true),
        JsonValueKind.False => Value.Of(false),
        JsonValueKind.Object or JsonValueKind.Array => Value.Of(element.GetRawText()),
        _ => Value.Empty,
    };

    private static string Text(JsonElement element)
    {
        try
        {
            return element.GetString()!;
        }
        catch (InvalidOperationException)
        {
            return Unescape(element.GetRawText()[1..^1]);
        }
    }

    private static string Name(JsonProperty property)
    {
        try
        {
            return property.Name;
        }
        catch (InvalidOperationException)
        {
            return Unescape(Encoding.UTF8.GetString(JsonMarshal.GetRawUtf8PropertyName(property)));
        }
    }

    /// <summary>
    /// A shop that cuts a text to a fixed length leaves half an emoji behind, \ud83d without its other half. .NET refuses the whole text then; here the half becomes the usual sign
    /// for a character that is none.
    /// </summary>
    private static string Unescape(string raw)
    {
        var text = new StringBuilder(raw.Length);
        for (var i = 0; i < raw.Length; i++)
        {
            if (raw[i] != '\\')
            {
                text.Append(raw[i]);
                continue;
            }

            var c = raw[++i];
            if (c == 'u')
            {
                text.Append((char)ushort.Parse(raw.AsSpan(i + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                i += 4;
                continue;
            }

            text.Append(c switch { 'n' => '\n', 'r' => '\r', 't' => '\t', 'b' => '\b', 'f' => '\f', _ => c });
        }

        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                i++;
            }
            else if (char.IsSurrogate(text[i]))
            {
                text[i] = '\uFFFD';
            }
        }

        return text.ToString();
    }

    /// <param name="outer">The path of the list around this one.</param>
    private sealed class Found(string? outer)
    {
        public string? Outer { get; } = outer;

        /// <summary>The names of the simple values in the entries.</summary>
        public HashSet<string> Fields { get; } = new(StringComparer.Ordinal);

        public int Rows { get; set; }

        /// <summary>The entries are objects or lists and not just words.</summary>
        public bool Records { get; set; }
    }
}
