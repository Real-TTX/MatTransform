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

    /// <summary>What the rows look like inside.</summary>
    private readonly ListNode? _row;

    public JsonFileReader(Stream stream, ReadOptions options, CancellationToken stop)
    {
        _document = Parse(stream, options.Encoding);
        var root = new ListNode(string.Empty, null);
        Look(_document.RootElement, root, stop);
        var lists = root.All().Where(node => node.Rows > 0 || node.Repeats).ToList();

        // without articles a list of words, else the whole file is one entry
        List = options.List?.Trim('/') ?? (ListChoice.Best(root) ?? lists.Find(node => node is { Repeats: true, Rows: > 0 }) ?? root).Path;
        Lists = [.. lists.Where(node => node.Rows > 0 && (node.IsList || node.IsArticle || node.Path == List)).DistinctBy(node => node.Path).Select(node => new SourceList(node.Path, node.Path, node.Rows))];
        _row = root.All().FirstOrDefault(node => node.Path == List);
        using var rows = Items(_document.RootElement, List, isRoot: true).GetEnumerator();
        if (rows.MoveNext())
        {
            _rowsAreLists = rows.Current.ValueKind == JsonValueKind.Array;
        }
        else if (options.List is not null && !lists.Exists(node => node.Repeats && node.Path == List))
        {
            throw new ReadException(ReadProblem.ListMissing, options.List) { Lists = Lists };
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
            throw new ReadException(ReadProblem.Damaged, e.LineNumber is { } line ? $"line {line + 1}" : e.Message, e) { Line = e.LineNumber + 1 };
        }
    }

    /// <summary>Notes everything inside the element, for the choice of the list.</summary>
    private static void Look(JsonElement element, ListNode node, CancellationToken stop)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            node.Repeats = true;
            node.Longest = Math.Max(node.Longest, element.GetArrayLength());
            foreach (var item in element.EnumerateArray())
            {
                node.HoldsRecords |= item.ValueKind is JsonValueKind.Object or JsonValueKind.Array;
                LookAtOne(item, node, stop);
            }
        }
        else if (element.ValueKind != JsonValueKind.Null)
        {
            LookAtOne(element, node, stop);
        }
    }

    private static void LookAtOne(JsonElement element, ListNode node, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        node.Rows++;
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                Look(property.Value, node.Child(Name(property)), stop);
            }
        }
        else if (node.WantsText && element.ValueKind is JsonValueKind.String or JsonValueKind.Number)
        {
            node.Note(element.ValueKind == JsonValueKind.String ? Text(element) : element.GetRawText());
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

    private List<KeyValuePair<string, Value>> Pairs(JsonElement item)
    {
        var pairs = new List<KeyValuePair<string, Value>>();
        if (item.ValueKind != JsonValueKind.Object)
        {
            pairs.Add(KeyValuePair.Create(SingleValue, ToValue(item)));
            return pairs;
        }

        foreach (var property in item.EnumerateObject())
        {
            var name = Name(property);
            Open(pairs, name, property.Value, _row?.Children.GetValueOrDefault(name));
        }

        return pairs;
    }

    /// <summary>One value, or all that are inside of it.</summary>
    private static void Open(List<KeyValuePair<string, Value>> pairs, string name, JsonElement element, ListNode? node)
    {
        if (node is { Opens: true } && element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                var inner = Name(property);
                Open(pairs, ValuesInside.Name(name, inner), property.Value, node.Children.GetValueOrDefault(inner));
            }
        }
        else if (node is { Opens: true } && element.ValueKind == JsonValueKind.Array)
        {
            var place = 0;
            foreach (var item in element.EnumerateArray())
            {
                Open(pairs, ValuesInside.Name(name, ++place), item, node);
            }
        }
        else if (ToValue(element) is var value && (!value.IsBlank || node is null or { Children.Count: 0 }))
        {
            pairs.Add(KeyValuePair.Create(name, value));
        }
    }

    private static Value ToValue(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => Value.Of(Text(element)),
        JsonValueKind.Number => element.TryGetDecimal(out var number) ? Value.Of(number) : Value.Of(element.GetRawText()),
        JsonValueKind.True => Value.Of(true),
        JsonValueKind.False => Value.Of(false),
        JsonValueKind.Object or JsonValueKind.Array => Value.OfError(element.GetRawText()),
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
}
