using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Unicode;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Writing;

internal static class JsonOutput
{
    private const int BytesToCollect = 64 * 1024;
    private static readonly JavaScriptEncoder Ascii = JavaScriptEncoder.Create(UnicodeRanges.BasicLatin);

    public static WriteResult Write(Stream stream, JsonFormat format, List<OutputColumn> columns, IEnumerable<ResultRow> rows)
    {
        if (columns.GroupBy(column => column.Field.TechnicalName, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1) is { } twice)
        {
            throw new OutputException(OutputProblem.NameTwice, twice.Key);
        }

        var (template, place) = string.IsNullOrWhiteSpace(format.Template) ? (null, null) : Template(format);
        if (format.WithMark)
        {
            stream.Write([0xEF, 0xBB, 0xBF]);
        }

        using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = format.Indented, Encoder = format.AsciiOnly ? Ascii : JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        var count = 0;
        WriteNode(template);
        writer.Flush();
        return new WriteResult(count, []);

        void WriteNode(JsonNode? node)
        {
            if (ReferenceEquals(node, place))
            {
                WriteRows();
            }
            else if (node is JsonObject parent)
            {
                writer.WriteStartObject();
                foreach (var (name, child) in parent)
                {
                    writer.WritePropertyName(name);
                    if (child is null)
                    {
                        writer.WriteNullValue();
                    }
                    else
                    {
                        WriteNode(child);
                    }
                }

                writer.WriteEndObject();
            }
            else if (node is JsonArray list)
            {
                writer.WriteStartArray();
                foreach (var child in list)
                {
                    if (child is null)
                    {
                        writer.WriteNullValue();
                    }
                    else
                    {
                        WriteNode(child);
                    }
                }

                writer.WriteEndArray();
            }
            else
            {
                node!.WriteTo(writer);
            }
        }

        void WriteRows()
        {
            writer.WriteStartArray();
            foreach (var row in rows)
            {
                writer.WriteStartObject();
                foreach (var column in columns)
                {
                    WriteValue(column, row.Values[column.Place]);
                }

                writer.WriteEndObject();
                count++;
                if (writer.BytesPending > BytesToCollect)
                {
                    writer.Flush();
                }
            }

            writer.WriteEndArray();
        }

        void WriteValue(OutputColumn column, Value value)
        {
            var name = column.Field.TechnicalName;
            switch (value.Kind)
            {
                case ValueKind.Empty when format.EmptyFields == EmptyFields.LeaveOut:
                    break;
                case ValueKind.Empty when format.EmptyFields == EmptyFields.Empty:
                    writer.WriteNull(name);
                    break;
                case ValueKind.Empty when format.EmptyFields == EmptyFields.ZeroOrEmptyText && column.IsNumber:
                    writer.WriteNumber(name, 0);
                    break;
                case ValueKind.Empty when format.EmptyFields == EmptyFields.ZeroOrEmptyText && column.Field.Type == Mapping.FieldType.YesNo:
                    writer.WriteBoolean(name, false);
                    break;
                case ValueKind.Empty:
                    writer.WriteString(name, string.Empty);
                    break;

                // a field for texts is a text in every row, also when Excel has a number in one of them
                case ValueKind.Number when column.IsText:
                    writer.WriteString(name, column.NumberText(value));
                    break;
                case ValueKind.YesNo when column.IsText:
                    writer.WriteString(name, value.AsText());
                    break;
                case ValueKind.Number:
                    writer.WritePropertyName(name);
                    writer.WriteRawValue(column.NumberText(value));
                    break;
                case ValueKind.YesNo:
                    writer.WriteBoolean(name, value.YesNo);
                    break;
                case ValueKind.Date:
                    writer.WriteString(name, column.DateText(value, format.DatePattern));
                    break;
                default:
                    writer.WriteString(name, value.AsText());
                    break;
            }
        }
    }

    /// <summary>The template and the node in it that the rows take the place of.</summary>
    private static (JsonNode Root, JsonNode Place) Template(JsonFormat format)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(format.Template!.TrimStart(OutputWriter.Mark), documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, AllowDuplicateProperties = false });
            ReadTexts(root);
        }
        catch (JsonException e)
        {
            throw new OutputException(OutputProblem.TemplateInvalid, e.LineNumber is { } line ? $"line {line + 1}" : null, e);
        }
        catch (InvalidOperationException e)
        {
            throw new OutputException(OutputProblem.TemplateInvalid, null, e);
        }

        var steps = (format.Path ?? string.Empty).Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (steps.Length == 0)
        {
            return root is not null && FirstEmptyList(root) is { } hole ? (root, hole) : throw new OutputException(OutputProblem.NoPlaceForRows);
        }

        var at = root;
        for (var i = 0; i < steps.Length; i++)
        {
            if (at is not JsonObject parent || !parent.TryGetPropertyValue(steps[i], out var next))
            {
                throw new OutputException(OutputProblem.PathMissing, steps[i]);
            }

            if (i == steps.Length - 1 && next is null)
            {
                // "items": null is a place as good as "items": []
                parent[steps[i]] = next = new JsonArray();
            }

            at = next;
        }

        // what stands there already would be gone
        return at is JsonArray { Count: 0 } ? (root!, at) : throw new OutputException(OutputProblem.NoPlaceForRows, format.Path);
    }

    /// <summary>Names and texts are only read when somebody asks for them, and half of an emoji is an error then.</summary>
    private static void ReadTexts(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject parent:
                foreach (var (_, child) in parent)
                {
                    ReadTexts(child);
                }

                break;
            case JsonArray list:
                foreach (var child in list)
                {
                    ReadTexts(child);
                }

                break;
            case JsonValue value when value.GetValueKind() == JsonValueKind.String:
                _ = value.GetValue<string>();
                break;
        }
    }

    private static JsonArray? FirstEmptyList(JsonNode node) => node switch
    {
        JsonArray { Count: 0 } hole => hole,
        JsonArray list => list.OfType<JsonNode>().Select(FirstEmptyList).FirstOrDefault(found => found is not null),
        JsonObject parent => parent.Select(child => child.Value is null ? null : FirstEmptyList(child.Value)).FirstOrDefault(found => found is not null),
        _ => null,
    };
}
