using MatTransform.Core.Documents;
using MatTransform.Engine.Mapping;

namespace MatTransform.Core.Profiles;

/// <summary>The parts of a profile in the order in which they are named. The names are stored.</summary>
public enum VersionPart
{
    Reading,
    Field,
    AllFields,
    RowRules,
    ResultRules,
    NextTime,
    Outputs,
}

/// <param name="Field">The id of the field, for <see cref="VersionPart.Field"/>.</param>
public sealed record VersionChange(VersionPart Part, string? Field = null);

/// <summary>What is new in a version, in a few words that everybody reads in their own language.</summary>
/// <param name="Changes">How many parts are new.</param>
/// <param name="Only">The part, when it is the only one.</param>
/// <param name="Field">The name that the field had then.</param>
public sealed record VersionTitle(int Changes, VersionPart? Only = null, string? Field = null)
{
    /// <summary>The first version of a profile.</summary>
    public static VersionTitle First { get; } = new(0);

    public static VersionTitle Of(IReadOnlyList<VersionChange> changes, FieldList fields)
    {
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(fields);
        if (changes is not [var only])
        {
            return new VersionTitle(changes.Count);
        }

        var name = only.Field is null ? null : fields.Find(only.Field)?.Field.Name ?? fields.Gone.FirstOrDefault(gone => gone.Id == only.Field)?.Name;
        return new VersionTitle(1, only.Part, name);
    }

    public string Text(string language) =>
        this == First ? TextCatalog.Get(language, "Version.First")
        : Only is null || (Only == VersionPart.Field && string.IsNullOrEmpty(Field)) ? TextCatalog.Get(language, Changes == 1 ? "Version.Changes.One" : "Version.Changes", Changes)
        : TextCatalog.Get(language, "VersionPart." + Only, Field);
}

/// <summary>Compares two versions of a profile.</summary>
public static class VersionDiff
{
    /// <returns>Nothing when both do the same with every list.</returns>
    public static IReadOnlyList<VersionChange> Between(ProfileContent before, ProfileContent after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var (old, now) = (before.Profile, after.Profile);
        var changes = new List<VersionChange>();
        Compare(VersionPart.Reading, new { old.Reading, old.Numbers, old.Dates }, new { now.Reading, now.Numbers, now.Dates });
        foreach (var field in old.Fields.Concat(now.Fields).Select(mapping => mapping.FieldId).Distinct())
        {
            Compare(VersionPart.Field, FieldOf(old, field), FieldOf(now, field), field);
        }

        Compare(VersionPart.AllFields, new { old.SharedSteps, old.SharedForAllFields }, new { now.SharedSteps, now.SharedForAllFields });
        Compare(VersionPart.RowRules, old.RowRules, now.RowRules);
        Compare(VersionPart.ResultRules, old.ResultRules, now.ResultRules);
        Compare(VersionPart.NextTime, new { before.AlwaysAsk }, new { after.AlwaysAsk });
        Compare(VersionPart.Outputs, new { before.Target, Outputs = before.Outputs.Order(StringComparer.Ordinal) }, new { after.Target, Outputs = after.Outputs.Order(StringComparer.Ordinal) });
        return changes;

        void Compare<T>(VersionPart part, T one, T other, string? field = null)
            where T : class?
        {
            if (EngineJson.Write(one) != EngineJson.Write(other))
            {
                changes.Add(new VersionChange(part, field));
            }
        }
    }

    /// <summary>A field without anything is the same as one that is not mentioned.</summary>
    private static FieldMapping FieldOf(Profile profile, string field) => profile.Fields.FirstOrDefault(mapping => mapping.FieldId == field) ?? new FieldMapping(field);
}
