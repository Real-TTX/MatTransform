using System.Text.Json.Serialization;
using MatTransform.Core.Documents;
using MatTransform.Engine.Reading;

namespace MatTransform.Core.Deliveries;

/// <summary>Sheets of a workbook, or lists in JSON and XML, that stand beside the one that is read. Nobody should believe that they went out too.</summary>
/// <param name="Read">The name of the one that is read.</param>
/// <param name="Left">The names of the others.</param>
/// <param name="IsKnown">Somebody has chosen the one for this profile, and there were the same others then.</param>
public sealed record OtherLists(string Read, IReadOnlyList<string> Left, bool IsKnown = false)
{
    /// <summary>What somebody has seen who chooses one of them.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> All => [Read, .. Left];

    /// <returns>Nothing when everything is read.</returns>
    public static OtherLists? Of(SourceTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        var read = table.List ?? "";
        var left = table.Lists.Where(list => list.Id != read && !Holds(read, list.Id) && !Holds(list.Id, read)).Select(list => list.Name).ToList();
        return left.Count == 0 ? null : new(table.Lists.FirstOrDefault(list => list.Id == read)?.Name ?? read, left);
    }

    /// <summary>The same for a profile, which may know them.</summary>
    public static OtherLists? Of(SourceTable table, ProfileContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return Of(table) is { } others ? others with { IsKnown = content.Profile.Reading.List is not null && !others.Left.Except(content.KnownLists).Any() } : null;
    }

    /// <summary>The prices inside of an article are read with it, and are no list of their own.</summary>
    private static bool Holds(string outer, string inner) => outer.Length == 0 || inner.StartsWith(outer + "/", StringComparison.Ordinal);
}
