using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Core.Targets;

/// <summary>
/// Three invented articles for the preview of an output. The second one has a text that needs quotation marks, the third one only what has to be there, so that one sees what happens to empty
/// fields.
/// </summary>
public static class SampleRows
{
    public const int Count = 3;

    private static readonly string[] Gtins = ["2000000000015", "2000000000022", "2000000000039"];

    public static IReadOnlyList<ResultRow> For(IReadOnlyList<TargetField> fields, string language)
    {
        ArgumentNullException.ThrowIfNull(fields);
        return [.. Enumerable.Range(0, Count).Select(row => new ResultRow(new SourceRow(row + 1, []), [.. fields.Select((field, place) => row == Count - 1 && place > 0 && !field.Required ? Value.Empty : Of(field, row, language))], []))];
    }

    private static Value Of(TargetField field, int row, string language)
    {
        var value = Known(field.TechnicalName.ToLowerInvariant(), language) is { } known && Fits(field.Type, known[row]) ? known[row] : Invented(field, row);
        return value.Kind == ValueKind.Number ? Value.Of(Math.Max(field.Minimum ?? value.Number, Math.Min(field.Maximum ?? value.Number, value.Number))) : value;
    }

    private static bool Fits(FieldType type, Value value) => value.Kind switch
    {
        ValueKind.Empty => true,
        ValueKind.Number => type is FieldType.Number or FieldType.Money || (type == FieldType.WholeNumber && decimal.IsInteger(value.Number)),
        ValueKind.Text => type == FieldType.Text,
        _ => false,
    };

    /// <summary>What everybody expects in a field with such a name. Everything else is made up from its type.</summary>
    private static Value[]? Known(string name, string language)
    {
        return name switch
        {
            "sku" or "mpn" => Texts("F-4410", "P-1008", "T-0077"),
            "name" => Texts(Word("Sample.Row.First"), Word("Sample.Row.Second"), Word("Sample.Row.Third")),
            "description" => Texts(Word("Sample.Row.Description"), "", ""),
            "brand" => Texts("Falkner", "Pellin", "Tannhof"),
            "supplier" => Texts("Lindvogel", "Lindvogel", "Lindvogel"),
            "category" => Texts(Word("Sample.Row.Category"), Word("Sample.Row.Category"), ""),
            "unit" => Texts(Word("Sample.Row.Unit"), Word("Sample.Row.Unit"), Word("Sample.Row.Unit")),
            "currency" => Texts("EUR", "EUR", "EUR"),
            "image_url" => Texts("https://example.com/f-4410.jpg", "https://example.com/p-1008.jpg", ""),
            "pack_size" => Numbers(10, 1, 50),
            "tax_rate" => Numbers(19, 19, 7),
            "price_net" => Numbers(2.49m, 1249m, 0.38m),
            "price_list" => Numbers(3.99m, 1499m, 0.59m),
            "tier2_qty" => Numbers(50, 5, 0),
            "tier2_price" => Numbers(2.39m, 1199m, 0),
            "tier3_qty" => Numbers(100, null, 0),
            "tier3_price" => Numbers(2.29m, null, 0),
            "tier4_qty" => Numbers(250, null, 0),
            "tier4_price" => Numbers(2.19m, null, 0),
            "tier5_qty" => Numbers(500, null, 0),
            "tier5_price" => Numbers(2.09m, null, 0),
            "lead_days" => Numbers(2, 14, 5),
            "weight_kg" => Numbers(0.42m, 18.5m, 0.01m),
            _ => null,
        };

        string Word(string key) => TextCatalog.Get(language, key);
    }

    private static Value[] Texts(params string[] texts) => [.. texts.Select(Value.Of)];

    private static Value[] Numbers(params decimal?[] numbers) => [.. numbers.Select(number => number is { } known ? Value.Of(known) : Value.Empty)];

    private static Value Invented(TargetField field, int row) => field.Type switch
    {
        FieldType.WholeNumber => Value.Of((decimal)((row + 1) * 10)),
        FieldType.Number => Value.Of((row + 1) * 1.25m),
        FieldType.Money => Value.Of((row + 1) * 2.5m),
        FieldType.Date => Value.Of(new DateTime(2027, row + 1, 15)),
        FieldType.DateTime => Value.Of(new DateTime(2027, row + 1, 15, 8, 30, 0)),
        FieldType.YesNo => Value.Of(row != 1),
        FieldType.Gtin => Value.Of(Gtins[row]),
        _ => Value.Of($"{field.Name} {row + 1}"),
    };
}
