using MatTransform.Engine.Reading;

namespace MatTransform.Core.Profiles;

/// <summary>By what a supplier is recognised.</summary>
/// <param name="Columns">Those of the last list that went out, see <see cref="SupplierProfile.KnownColumns"/>.</param>
/// <param name="FileStem">See <see cref="SupplierFile.StemOf"/>.</param>
public sealed record KnownSupplier(long Id, IReadOnlyList<string> Columns, string? FileStem);

/// <summary>Says whose list it is, or that nobody can tell. A list that is recognised may go out without a person, so a guess is no answer.</summary>
public static class ImportMatcher
{
    /// <summary>Fewer names than this are in the lists of many suppliers.</summary>
    private const int EnoughNames = 4;

    /// <summary>"liste" says nothing, and shorter names say less.</summary>
    private const int EnoughLetters = 4;

    /// <param name="columns">The columns as MatTransform finds them by itself.</param>
    /// <returns>Nothing when no supplier fits, or more than one.</returns>
    public static KnownSupplier? Find(IReadOnlyCollection<string> columns, string fileName, IReadOnlyList<KnownSupplier> suppliers)
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(suppliers);
        var all = columns.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var real = columns.Where(name => MadeUpName.Of(name) is null).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var byColumns = suppliers.Where(supplier => Fits(supplier, real)).ToList();
        if (byColumns is [var only])
        {
            return only;
        }

        var stem = SupplierFile.StemOf(fileName);
        var candidates = byColumns.Count > 0 ? byColumns : suppliers.Where(supplier => HasTheSame(supplier, all));
        return stem is not { Length: >= EnoughLetters } ? null : candidates.Where(supplier => supplier.FileStem == stem).ToList() is [var named] ? named : null;
    }

    /// <summary>Enough names are the same, hardly any is missing, and most of the list is known.</summary>
    private static bool Fits(KnownSupplier supplier, HashSet<string> columns)
    {
        var (there, known) = SupplierFile.Match(supplier.Columns, columns);
        return there >= EnoughNames && known - there <= Math.Max(1, known / 10) && there * 2 >= columns.Count;
    }

    /// <summary>With only a few names, or none at all, everything has to be the same.</summary>
    private static bool HasTheSame(KnownSupplier supplier, HashSet<string> columns) => supplier.Columns.Count > 0 && columns.SetEquals(supplier.Columns);
}
