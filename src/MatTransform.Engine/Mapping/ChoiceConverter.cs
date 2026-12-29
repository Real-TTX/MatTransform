using System.Text.Json;
using System.Text.Json.Serialization;

namespace MatTransform.Engine.Mapping;

/// <summary>
/// Stores a choice as its word. The converter of .NET would also take a number or two words with a comma between them, and make a choice of them that does not exist.
/// </summary>
internal sealed class ChoiceConverter : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) => typeToConvert.IsEnum;

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) => (JsonConverter)Activator.CreateInstance(typeof(Words<>).MakeGenericType(typeToConvert))!;

    private sealed class Words<T> : JsonConverter<T>
        where T : struct, Enum
    {
        private static readonly Dictionary<T, string> Of = Enum.GetValues<T>().ToDictionary(choice => choice, choice => JsonNamingPolicy.CamelCase.ConvertName(choice.ToString()));

        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var word = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
            return Of.FirstOrDefault(choice => string.Equals(choice.Value, word, StringComparison.OrdinalIgnoreCase)) is { Value: not null } found ? found.Key : throw new JsonException();
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => writer.WriteStringValue(Of[value]);
    }
}
