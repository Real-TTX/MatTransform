using MatTransform.Engine.Reading;

namespace MatTransform.Core.Profiles;

/// <summary>By what the next file of a supplier is recognised.</summary>
public static class SupplierFile
{
    /// <summary>The name of the file without its ending and its numbers: "tannhof_preise_2027-02.xlsx" and the one of March have the same.</summary>
    public static string? StemOf(string fileName)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        var stem = string.Concat(Path.GetFileNameWithoutExtension(fileName).Where(char.IsLetter)).ToLowerInvariant();
        return stem.Length == 0 ? null : stem[..Math.Min(stem.Length, Limits.Word)];
    }

    /// <summary>How many of the columns that a profile uses are in the file. Names that MatTransform has made up for columns without one are in every other file too, so they say nothing.</summary>
    /// <returns>Those that are there, and all.</returns>
    public static (int There, int All) Match(IReadOnlyCollection<string> known, IReadOnlySet<string> columns)
    {
        ArgumentNullException.ThrowIfNull(known);
        ArgumentNullException.ThrowIfNull(columns);
        var named = known.Where(name => MadeUpName.Of(name) is null).ToList();
        return (named.Count(columns.Contains), named.Count);
    }
}
