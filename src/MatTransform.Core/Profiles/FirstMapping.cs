using System.Text.Json;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Core.Profiles;

/// <summary>What a new profile begins with: a column for each field where there is a reason, and nothing that is only a guess.</summary>
public static class FirstMapping
{
    private static readonly string[] SupplierWords = ["supplier", "vendor", "lieferant"];
    private static readonly string[] CurrencyWords = ["currency", "währung", "waehrung"];

    /// <param name="supplier">Fills the field that asks for the supplier when no column does.</param>
    public static IReadOnlyList<FieldMapping> Of(IReadOnlyList<FoundColumn> columns, FieldList fields, WordList words, string supplier)
    {
        ArgumentNullException.ThrowIfNull(fields);
        var mapped = Of(columns, fields, words);
        var asks = fields.Rows.Where(row => row.Field.Type == FieldType.Text && SupplierWords.Any(word => IsCalled(row.Field, word)) && mapped.All(mapping => mapping.FieldId != row.Field.Id));
        return [.. mapped, .. asks.Select(row => new FieldMapping(row.Field.Id) { Steps = [new FixedValue(supplier)] })];
    }

    /// <summary>The field takes the currency of the prices.</summary>
    public static bool IsForCurrency(TargetField field)
    {
        ArgumentNullException.ThrowIfNull(field);
        return field.Type == FieldType.Text && CurrencyWords.Any(word => IsCalled(field, word));
    }

    public static IReadOnlyList<FieldMapping> Of(IReadOnlyList<FoundColumn> columns, FieldList fields, WordList words)
    {
        ArgumentNullException.ThrowIfNull(fields);
        var found = columns.ToDictionary(column => column.Name, StringComparer.Ordinal);
        return [.. Suggest([.. found.Keys], fields, words).Select(one => new FieldMapping(one.FieldId, one.Column) { Steps = StepsFor(fields.Find(one.FieldId)!.Field, found[one.Column].Samples) })];
    }

    public static IReadOnlyList<Suggestion> Suggest(IReadOnlyList<string> columns, FieldList fields, WordList words)
    {
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(words);
        return MappingSuggester.Suggest(columns, fields.ForEngine(), [.. words.Rows.Select(row => row.Entry)]);
    }

    /// <summary>Without "take the first number" nothing of "2,49 €" can be read. It is only added when it helps with most of what the field could not read.</summary>
    public static IReadOnlyList<Step> StepsFor(TargetField field, IReadOnlyList<FoundSample> samples)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(samples);
        if (!TypedValue.IsNumber(field.Type) || samples.Count == 0)
        {
            return [];
        }

        IReadOnlyList<Step> first = [new FirstNumber()];
        var open = field with { Minimum = null, Maximum = null, Required = false };
        using var file = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(samples.Select((sample, line) => new { value = Raw(sample), line })));
        using var table = SourceTable.Open(file, "samples.json", new ReadOptions { Kind = FileKind.Json });
        var wrong = Wrong([]);
        return wrong > 0 && Wrong(first) * 2 <= wrong ? first : [];

        int Wrong(IReadOnlyList<Step> steps)
        {
            var profile = new Profile { Fields = [new FieldMapping(open.Id, "value") { Steps = steps }] };
            return new Transformation(table, [open], profile).Rows().Count(row => row.Problems.Any(problem => problem.Problem.Code is ProblemCode.NotANumber or ProblemCode.NumberUnclear));
        }
    }

    private static bool IsCalled(TargetField field, string word) => field.Name.Equals(word, StringComparison.OrdinalIgnoreCase) || field.TechnicalName.Equals(word, StringComparison.OrdinalIgnoreCase);

    private static object Raw(FoundSample sample) =>
        sample.Kind == ValueKind.Number && decimal.TryParse(sample.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number) ? number : sample.Text;
}
