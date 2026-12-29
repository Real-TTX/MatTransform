using System.Globalization;
using MatTransform.Core.Deliveries;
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
    Outputs,

    /// <summary>Whether the next list goes out by itself.</summary>
    NextTime,
}

/// <param name="Field">The id of the field, for <see cref="VersionPart.Field"/>.</param>
/// <param name="Asks">The next list waits for a person now, or does not any more, for <see cref="VersionPart.NextTime"/>.</param>
public sealed record VersionChange(VersionPart Part, string? Field = null, bool Asks = false);

/// <summary>What is new in a version, in a few words that everybody reads in their own language.</summary>
/// <param name="Changes">How many parts are new.</param>
/// <param name="Only">The part, when it is the only one.</param>
/// <param name="Field">The name that the field had then.</param>
/// <param name="Origin">Where the version comes from, when nobody has made it in the workbench.</param>
/// <param name="Names">What stands in the sentence of <paramref name="Origin"/>.</param>
/// <param name="Asks">See <see cref="VersionChange.Asks"/>.</param>
public sealed record VersionTitle(int Changes, VersionPart? Only = null, string? Field = null, VersionOrigin? Origin = null, IReadOnlyList<string>? Names = null, bool Asks = false)
{
    /// <summary>The first version of a profile.</summary>
    public static VersionTitle First { get; } = new(0);

    /// <summary>The first version of a profile that was made from another one.</summary>
    public static VersionTitle CopyOf(string supplier) => new(0, Origin: VersionOrigin.Copied, Names: [supplier]);

    /// <param name="number">The version that holds again.</param>
    public static VersionTitle Back(int number) => new(0, Origin: VersionOrigin.Restored, Names: [number.ToString(CultureInfo.InvariantCulture)]);

    /// <summary>A list has turned out to be none of this supplier, and what it has taught does not hold any more.</summary>
    /// <param name="number">The version that holds again.</param>
    public static VersionTitle Undone(int number) => new(0, Origin: VersionOrigin.Undone, Names: [number.ToString(CultureInfo.InvariantCulture)]);

    /// <summary>What stood in a backup holds again.</summary>
    /// <param name="made">The day on which the backup was made.</param>
    public static VersionTitle FromBackup(DateOnly made) => new(0, Origin: VersionOrigin.Backup, Names: [made.ToString("O", CultureInfo.InvariantCulture)]);

    /// <summary>The supplier is called something else, and so are the fields that say who it is.</summary>
    public static VersionTitle Renamed(IReadOnlyList<string> fields, string name, string old) => new(1, Origin: VersionOrigin.Renamed, Names: [string.Join(", ", fields), name, old]);

    /// <summary>Columns are called something else from now on.</summary>
    public static VersionTitle Answered(IReadOnlyList<ColumnAnswer> learned)
    {
        ArgumentNullException.ThrowIfNull(learned);
        return learned is [var only] ? new(1, Origin: VersionOrigin.Answered, Names: [only.NewColumn!, only.Column]) : new(learned.Count, Origin: VersionOrigin.Answered, Names: [learned.Count.ToString(CultureInfo.InvariantCulture)]);
    }

    public static VersionTitle Of(IReadOnlyList<VersionChange> changes, FieldList fields)
    {
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(fields);
        if (changes is not [var only])
        {
            return new VersionTitle(changes.Count);
        }

        var name = only.Field is null ? null : fields.Find(only.Field)?.Field.Name ?? fields.Gone.FirstOrDefault(gone => gone.Id == only.Field)?.Name;
        return new VersionTitle(1, only.Part, name, Asks: only.Asks);
    }

    public string Text(string language) =>
        Origin == VersionOrigin.Backup ? TextCatalog.Get(language, "VersionOrigin.Backup", DateOnly.ParseExact(Names![0], "O", CultureInfo.InvariantCulture).ToString(TextCatalog.Get(language, "Check.Day") + " yyyy", CultureInfo.GetCultureInfo(language)))
        : Origin is { } origin ? TextCatalog.Get(language, $"VersionOrigin.{origin}{(origin == VersionOrigin.Answered && Names!.Count == 1 ? ".Many" : "")}", [.. Names!])
        : Changes == 0 ? TextCatalog.Get(language, "Version.First")
        : Only is null || (Only == VersionPart.Field && string.IsNullOrEmpty(Field)) ? TextCatalog.Get(language, Changes == 1 ? "Version.Changes.One" : "Version.Changes", Changes)
        : TextCatalog.Get(language, $"VersionPart.{Only}{(Asks ? ".Asks" : "")}", Field);
}

/// <summary>Where a version comes from that nobody has made in the workbench. The names are stored.</summary>
public enum VersionOrigin
{
    Copied,
    Restored,
    Answered,
    Renamed,
    Backup,
    Undone,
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
        Compare(VersionPart.Reading, new { old.Reading, old.Numbers, old.Dates, before.KnownLists }, new { now.Reading, now.Numbers, now.Dates, after.KnownLists });
        foreach (var field in old.Fields.Concat(now.Fields).Select(mapping => mapping.FieldId).Distinct())
        {
            Compare(VersionPart.Field, FieldOf(old, field), FieldOf(now, field), field);
        }

        Compare(VersionPart.AllFields, new { old.SharedSteps, old.SharedForAllFields }, new { now.SharedSteps, now.SharedForAllFields });
        Compare(VersionPart.RowRules, old.RowRules, now.RowRules);
        Compare(VersionPart.ResultRules, old.ResultRules, now.ResultRules);

        Compare(VersionPart.Outputs, new { before.Target, Outputs = before.Outputs.Order(StringComparer.Ordinal) }, new { after.Target, Outputs = after.Outputs.Order(StringComparer.Ordinal) });
        if (before.AlwaysAsk != after.AlwaysAsk)
        {
            changes.Add(new VersionChange(VersionPart.NextTime, Asks: after.AlwaysAsk));
        }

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
