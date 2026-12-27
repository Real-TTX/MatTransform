using MatTransform.Core.Common;
using MatTransform.Core.Documents;
using MatTransform.Core.Rules;
using MatTransform.Core.Targets;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Writing;

namespace MatTransform.Core.Seed;

/// <summary>
/// What a new installation begins with: a target with its fields, its dictionary and three files, and two rules. The keys are written down here, so that what is brought along from another
/// installation finds its fields.
/// </summary>
public static class SampleTarget
{
    private const string SkuKey = "sku", NameField = "name", GtinKey = "gtin", PackKey = "pack_size", PriceKey = "price_net", AvailableKey = "available";
    private const int FirstTier = 2, LastTier = 5;

    /// <summary>The fields apart from the tiers. The key is also the first name in the file.</summary>
    private static readonly (string Key, FieldGroup Group, FieldType Type, bool Required, bool Described)[] Fields =
    [
        (SkuKey, FieldGroup.Article, FieldType.Text, true, true),
        (NameField, FieldGroup.Article, FieldType.Text, true, false),
        ("description", FieldGroup.Article, FieldType.Text, false, false),
        ("brand", FieldGroup.Article, FieldType.Text, false, false),
        ("mpn", FieldGroup.Article, FieldType.Text, false, false),
        (GtinKey, FieldGroup.Article, FieldType.Gtin, false, false),
        ("category", FieldGroup.Article, FieldType.Text, false, false),
        (PackKey, FieldGroup.Article, FieldType.WholeNumber, true, true),
        ("unit", FieldGroup.Article, FieldType.Text, false, false),
        (PriceKey, FieldGroup.Prices, FieldType.Money, false, true),
        ("currency", FieldGroup.Prices, FieldType.Text, true, false),
        ("tax_rate", FieldGroup.Prices, FieldType.WholeNumber, true, false),
        ("price_list", FieldGroup.Prices, FieldType.Money, false, true),
        (AvailableKey, FieldGroup.Stock, FieldType.YesNo, false, false),
        ("lead_days", FieldGroup.Stock, FieldType.WholeNumber, false, false),
        ("weight_kg", FieldGroup.Stock, FieldType.Number, false, false),
        ("valid_from", FieldGroup.Stock, FieldType.Date, false, true),
        ("image_url", FieldGroup.Stock, FieldType.Text, false, false),
        ("supplier", FieldGroup.Stock, FieldType.Text, true, false),
    ];

    /// <summary>Lower and upper limit of the fields that have one.</summary>
    private static readonly Dictionary<string, (decimal? Minimum, decimal? Maximum)> Between = new() { [PriceKey] = (0.01m, null), ["price_list"] = (0, null), ["tax_rate"] = (0, 100) };

    /// <summary>German headers are what these lists have, whatever language the person speaks.</summary>
    private static readonly (string Key, string Word, string Field)[] Words =
    [
        ("word-ek", "EK netto", PriceKey), ("word-vk1", "VK1", PriceKey), (WordList.SameName, "", ""), ("word-gtin", "GTIN", GtinKey), ("word-ean", "EAN*", GtinKey), ("word-artnr", "Art*Nr*", SkuKey),
        ("word-itemno", "Item*No*", SkuKey),
        ("word-vpe", "VPE", PackKey), ("word-stock", "Bestand*", AvailableKey), ("word-dealer", "Händlerpreis*", PriceKey), ("word-net", "Nettopreis*", PriceKey), ("word-net-ek", "Netto-EK*", PriceKey), ("word-ek-any", "EK*", PriceKey), ("word-buy", "Einkaufspreis*", PriceKey), ("word-dealer-en", "Dealer price*", PriceKey), ("word-net-en", "Net price*", PriceKey), ("word-price-net", "Pric*net*", PriceKey),
        ("word-rrp", "UVP*", "price_list"), ("word-list", "Listenpreis*", "price_list"), ("word-list-en", "List price*", "price_list"),
        ("word-brand", "Hersteller", "brand"), ("word-mpn", "Hersteller*Nr*", "mpn"), ("word-title", "Artikelbezeichnung*", NameField), ("word-title-en", "Title", NameField), ("word-title-de", "Title / de", NameField), ("word-stock-en", "Stock*", AvailableKey), ("word-unit", "ME", "unit"), ("word-group", "Produktgruppe*", "category"),
        ("word-vat", "MwSt*", "tax_rate"), ("word-lead", "Lieferzeit*", "lead_days"), ("word-weight", "Gewicht*", "weight_kg"),
    ];

    public static IEnumerable<string> FieldKeys => Fields.Select(row => row.Key);

    public static IEnumerable<string> DescribedKeys => Fields.Where(row => row.Described).Select(row => row.Key);

    public static Target Target(string language)
    {
        var name = Text(language, "Sample.Target");
        return new Target
        {
            Key = "articles",
            Name = name,
            NameKey = NameKey.Of(name),
            TechnicalName = "articles",
            Fields = new FieldList([.. Fields.Select(field => Row(language, field.Key, field.Group, field.Type, field.Required, field.Described)).Concat(Tiers(language)).OrderBy(row => row.Group)]),
            Words = new WordList([.. Words.Select(word => word.Key == WordList.SameName ? WordList.New.Rows[0] : new WordRow(word.Key, new WordEntry(word.Word, word.Field)))]),
        };
    }

    public static IReadOnlyList<TargetOutput> Outputs(string language, Target target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return
        [
            Output("webshop1", Text(language, "Sample.Shop"), 0, new CsvFormat { GuardFormulas = true }, [SkuKey, NameField, "brand", GtinKey, PackKey, PriceKey, AvailableKey, "valid_from"]),
            Output("cashdesk", Text(language, "Sample.CashDesk"), 1, new JsonFormat(), [SkuKey, NameField, GtinKey, PriceKey, "price_list", "tax_rate", "currency"]),
            Output("archive1", Text(language, "Sample.Archive"), 2, new XmlFormat { Path = "articles", EmptyFields = EmptyFields.Empty }, [.. target.Fields.Rows.Select(row => row.Field.Id)]),
        ];
    }

    public static IReadOnlyList<SavedRule> Rules(string language, Target target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var repeated = Text(language, "Sample.Rule.Repeated");
        return
        [
            TidyText(language),
            new SavedRule { Key = "repeated", Name = repeated, NameKey = NameKey.Of(repeated), Stage = RuleStage.Result, TargetId = target.Id, Content = new RuleContent(Row: new DropRepeated(SkuKey, Occurrence.Last)) },
        ];
    }

    private static SavedRule TidyText(string language)
    {
        var name = Text(language, "Step.TidySpaces");
        return new SavedRule
        {
            Key = "tidytext",
            Name = name,
            NameKey = NameKey.Of(name),
            Stage = RuleStage.Shared,
            Content = new RuleContent([new TidySpaces()]),
            TestValues = $"  {Text(language, "Sample.Row.First")}\n{Text(language, "Sample.Row.Third").Replace(" ", "  ", StringComparison.Ordinal)} ",
        };
    }

    private static TargetOutput Output(string key, string name, int place, OutputFormat format, IReadOnlyList<string> fields) =>
        new() { Key = key, Name = name, NameKey = NameKey.Of(name), Place = place, Content = new Output(name, format) { Fields = fields } };

    private static IEnumerable<FieldRow> Tiers(string language) => Enumerable.Range(FirstTier, LastTier - FirstTier + 1).SelectMany(tier => new[]
    {
        new FieldRow(new TargetField($"tier{tier}_qty", Text(language, "Sample.TierQuantity", tier), $"tier{tier}_qty", FieldType.WholeNumber), FieldGroup.Tiers),
        new FieldRow(new TargetField($"tier{tier}_price", Text(language, "Sample.TierPrice", tier), $"tier{tier}_price", FieldType.Money), FieldGroup.Tiers),
    });

    private static FieldRow Row(string language, string key, FieldGroup group, FieldType type, bool required, bool described)
    {
        var (minimum, maximum) = Between.GetValueOrDefault(key);
        return new FieldRow(
            new TargetField(key, TextCatalog.Get(language, "Sample.Field." + key), key, type) { Required = required, Minimum = minimum, Maximum = maximum },
            group,
            described ? TextCatalog.Get(language, "Sample.FieldText." + key) : null);
    }

    private static string Text(string language, string key, params object?[] values) => TextCatalog.Get(language, key, values);
}
