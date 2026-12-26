namespace MatTransform.Engine.Reading;

/// <summary>A list in a JSON or XML file that may be the one with the articles.</summary>
/// <param name="Fields">How many simple values its entries have.</param>
/// <param name="Outer">The list around it, null when there is none.</param>
internal sealed record ListCandidate(string Path, int Rows, int Fields, string? Outer)
{
    public long Values => (long)Rows * Math.Max(1, Fields);
}

/// <summary>
/// Which list holds the articles. Lists inside of lists are the hard part: variants and tiers belong to an article, but articles also belong to a category.
/// A wrong choice is not lost, because the user sees all lists and can take another one.
/// </summary>
internal static class ListChoice
{
    private const int ManyInOne = 50;
    private const int FarTooManyInOne = 500;

    /// <summary>The list with the most values among those that stand side by side, the first one when two are alike. Null when there is none.</summary>
    public static ListCandidate? Best(IReadOnlyList<ListCandidate> candidates) =>
        candidates.Where(candidate => candidate.Outer is null).Select(candidate => candidate.Inside(candidates)).MaxBy(candidate => candidate.Values);

    private static ListCandidate Inside(this ListCandidate outer, IReadOnlyList<ListCandidate> candidates)
    {
        var inner = candidates.Where(candidate => candidate.Outer == outer.Path).MaxBy(candidate => candidate.Values);
        return inner is not null && IsOnlyAGroup(outer, inner) ? inner.Inside(candidates) : outer;
    }

    /// <summary>A category says less than the articles in it, or it has far more of them than an article has tiers.</summary>
    private static bool IsOnlyAGroup(ListCandidate outer, ListCandidate inner)
    {
        var each = inner.Rows / Math.Max(1, outer.Rows);
        return inner.Fields > outer.Fields || each >= FarTooManyInOne || (each >= ManyInOne && inner.Fields * 2 >= outer.Fields);
    }
}
