using System.Text;
using System.Text.Json;

namespace MatTransform.Core.Documents;

/// <summary>An object or a list inside of a JSON value, for people: <c>{"net":39.5,"currency":"EUR"}</c> becomes <c>net 39.5 · currency EUR</c>.</summary>
public static class NestedJson
{
    private static readonly JsonReaderOptions Tolerant = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = 256 };

    /// <summary>The end of the text may be missing. A text that is no object and no list stays as it is.</summary>
    public static string Line(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length == 0 || text[0] is not ('{' or '['))
        {
            return text;
        }

        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(text), isFinalBlock: false, new JsonReaderState(Tolerant));
        var parts = new List<string>();
        var name = string.Empty;
        try
        {
            while (reader.Read())
            {
                if (reader.TokenType is JsonTokenType.String or JsonTokenType.Number or JsonTokenType.True or JsonTokenType.False)
                {
                    parts.Add($"{name} {(reader.TokenType == JsonTokenType.String ? reader.GetString() : Encoding.UTF8.GetString(reader.ValueSpan))}".Trim());
                }

                name = reader.TokenType switch
                {
                    JsonTokenType.PropertyName => reader.GetString(),
                    JsonTokenType.StartArray => name, // the name of a list stands before its first value
                    _ => string.Empty,
                };
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return text; // no JSON at all, or half a character in it
        }

        return parts.Count == 0 ? text : string.Join(" · ", parts) + (reader.CurrentDepth > 0 ? " …" : string.Empty);
    }
}
