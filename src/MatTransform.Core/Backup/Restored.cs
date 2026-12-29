using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;

namespace MatTransform.Core.Backup;

/// <summary>What can be taken from a backup or left. The order is the one of the page.</summary>
public enum RestoreArea
{
    Targets,
    Outputs,
    Words,
    Rules,
    Profiles,
    Settings,
}

/// <summary>What a restore would do in one area.</summary>
/// <param name="OnlyHere">What is not in the backup. It stays.</param>
public sealed record AreaCount(RestoreArea Area, int New, int Changed, int Same, int OnlyHere)
{
    /// <summary>What the new ones are called.</summary>
    public IReadOnlyList<string> NewNames { get; init; } = [];

    /// <summary>What the changed ones are called now.</summary>
    public IReadOnlyList<string> ChangedNames { get; init; } = [];

    public bool HasNews => New + Changed > 0;

    /// <summary>The backup says something about it.</summary>
    public bool IsInFile => New + Changed + Same > 0;
}

/// <summary>How many deliveries stay for each supplier, 0 for all.</summary>
public sealed record KeepCompared(int Here, int File)
{
    /// <summary>A smaller number would delete deliveries for good, and a restore never deletes anything.</summary>
    public bool IsLower => File != 0 && (Here == 0 || File < Here);
}

/// <summary>One thing after the restore.</summary>
/// <param name="Before">As it is now; nothing when it is new here.</param>
public sealed record Restored<T>(T After, T? Before, bool IsChanged)
    where T : class;

/// <summary>The outputs of a target after the restore, in their order, with those that are only here.</summary>
public sealed record RestoredOutputs(string Target, IReadOnlyList<Restored<BackupOutput>> Rows, bool IsSorted);

public sealed record RestoredWords(string Target, WordList After);

/// <summary>What stands in both lists, put together. Nothing of either is lost.</summary>
public static class Together
{
    /// <summary>The order of the file. What is only here goes on standing behind the same one as before.</summary>
    public static IReadOnlyList<T> Of<T>(IEnumerable<T> file, IEnumerable<T> here, Func<T, string> keyOf)
    {
        var all = new LinkedList<T>(file);
        var there = new Dictionary<string, LinkedListNode<T>>(StringComparer.Ordinal);
        for (var at = all.First; at is not null; at = at.Next)
        {
            there[keyOf(at.Value)] = at;
        }

        LinkedListNode<T>? before = null;
        foreach (var one in here)
        {
            if (there.TryGetValue(keyOf(one), out var known))
            {
                before = known;
            }
            else
            {
                there[keyOf(one)] = before = before is null ? all.AddFirst(one) : all.AddAfter(before, one);
            }
        }

        return [.. all];
    }

    /// <summary>Whether two profiles do the same with every list.</summary>
    public static bool DoTheSame(ProfileContent one, ProfileContent other) => VersionDiff.Between(one, other).Count == 0;

    /// <summary>Whether two documents are written down in the same way.</summary>
    public static bool AreSame<T>(T one, T other) => EngineJson.Write(one) == EngineJson.Write(other);
}
