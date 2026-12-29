using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using MatTransform.Engine.Mapping;

namespace MatTransform.Core.Documents;

/// <summary>How fields, words, outputs and rules are written down: in the database, in a form and for comparing two of them.</summary>
public static class EngineJson
{
    /// <summary>The number of the way in which they are written. A later one is read differently.</summary>
    public const int Format = 1;

    public static JsonSerializerOptions Options { get; } = new(Profile.Json)
    {
        WriteIndented = false,
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        Converters = { new CleanTextConverter() },
    };

    public static string Write<T>(T document) => JsonSerializer.Serialize(document, Options);

    /// <exception cref="JsonException">The text is something else.</exception>
    public static T Read<T>(string text) => JsonSerializer.Deserialize<T>(text, Options) ?? throw new JsonException("There is nothing in it.");

    /// <summary>
    /// A form that shows one part of a document carries this along. When it is another one at saving, somebody else has changed the same part in the meantime. Nothing for a part that is not
    /// there yet.
    /// </summary>
    public static string HashOf<T>(T? part) => part is null ? "" : Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(part, Options)).AsSpan(..12));

    private sealed class CleanTextConverter : JsonConverter<string>
    {
        public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.GetString();

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(CleanText.Of(value));
    }
}
