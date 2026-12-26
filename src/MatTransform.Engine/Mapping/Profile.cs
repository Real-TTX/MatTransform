using System.Text.Json;
using System.Text.Json.Serialization;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Mapping;

/// <summary>How a field gets its value: from a column, then through the steps.</summary>
/// <param name="Column">The name of the column, null when the steps bring the value.</param>
public sealed record FieldMapping(string FieldId, string? Column = null)
{
    public IReadOnlyList<Step> Steps { get; init; } = [];

    /// <summary>The shared steps that do not apply to this field, by their id.</summary>
    public IReadOnlyList<string> WithoutShared { get; init; } = [];
}

/// <summary>A step for many fields at once.</summary>
public sealed record SharedStep(string Id, Step Step);

/// <summary>Everything that turns the lists of one supplier into the fields of the user.</summary>
public sealed record Profile
{
    /// <summary>
    /// For storing a profile: small names, words instead of numbers, nothing that is empty. The parts may come back in any order, as a database gives them. When one is missing that has
    /// to be there, reading throws a <see cref="JsonException"/> instead of going on without it.
    /// </summary>
    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        AllowOutOfOrderMetadataProperties = true,
        RespectRequiredConstructorParameters = true,
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>For JSON and XML the list the profile was made with belongs in here. Else a file with fewer articles may give another list.</summary>
    public ReadOptions Reading { get; init; } = ReadOptions.Automatic;

    /// <summary>How numbers are written in all columns, null to find out for each column.</summary>
    public NumberStyle? Numbers { get; init; }

    /// <summary>How dates are written in all columns, null to find out for each column.</summary>
    public DateStyle? Dates { get; init; }

    /// <summary>
    /// Where the user is, for example <c>Europe/Berlin</c>. Times with a zone of their own, 2026-12-31T23:00:00Z, become the time there. Null leaves every time as it is written.
    /// </summary>
    public string? TimeZone { get; init; }

    /// <summary>For the rows of the file, before any field gets its value. They speak of columns.</summary>
    public IReadOnlyList<RowRule> RowRules { get; init; } = [];

    /// <summary>Run before the steps of a field, skip empty values and know nothing but the value.</summary>
    public IReadOnlyList<SharedStep> SharedSteps { get; init; } = [];

    /// <summary>The shared steps are for all fields and not only for text and EAN.</summary>
    public bool SharedForAllFields { get; init; }

    public IReadOnlyList<FieldMapping> Fields { get; init; } = [];

    /// <summary>For the finished rows. They speak of fields.</summary>
    public IReadOnlyList<RowRule> ResultRules { get; init; } = [];
}

/// <summary>The rules that several profiles share, by their name.</summary>
public sealed record RuleLibrary
{
    public static RuleLibrary Empty { get; } = new();

    public IReadOnlyDictionary<string, IReadOnlyList<Step>> Steps { get; init; } = new Dictionary<string, IReadOnlyList<Step>>();

    public IReadOnlyDictionary<string, RowRule> Rows { get; init; } = new Dictionary<string, RowRule>();
}
