using MatTransform.Core.Documents;
using MatTransform.Engine.Rules;

namespace MatTransform.Core.Rules;

/// <summary>
/// Names each step of a list, and each rule for rows, by what it does and not by its place. So a click still means the same one when another was moved or removed in the meantime. Of two
/// equal ones the second has a number behind its name; which of them goes makes no difference.
/// </summary>
public static class StepKeys
{
    private const int Length = 12;

    public static IReadOnlyList<string> Of(IReadOnlyList<Step> steps) => Named(steps, step => step with { Off = false });

    public static IReadOnlyList<string> Of(IReadOnlyList<RowRule> rules) => Named(rules, rule => rule with { Off = false });

    /// <exception cref="ConflictException">The step is gone, or somebody has changed it.</exception>
    public static int Find(IReadOnlyList<Step> steps, string? key) => Find(Of(steps), key);

    /// <inheritdoc cref="Find(IReadOnlyList{Step}, string?)"/>
    public static int Find(IReadOnlyList<RowRule> rules, string? key) => Find(Of(rules), key);

    /// <summary>The places of the steps in their new order. Steps that are gone since then are left out.</summary>
    /// <exception cref="ConflictException">A step has been added or changed: nobody knows where it belongs.</exception>
    public static IReadOnlyList<int> Order(IReadOnlyList<Step> steps, IReadOnlyList<string> keys) => Order(Of(steps), keys);

    /// <inheritdoc cref="Order(IReadOnlyList{Step}, IReadOnlyList{string})"/>
    public static IReadOnlyList<int> Order(IReadOnlyList<RowRule> rules, IReadOnlyList<string> keys) => Order(Of(rules), keys);

    private static List<string> Named<T>(IReadOnlyList<T> all, Func<T, T> switchedOn)
    {
        ArgumentNullException.ThrowIfNull(all);
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        return [.. all.Select(one =>
        {
            var key = EngineJson.HashOf(switchedOn(one))[..Length];
            var times = seen[key] = seen.GetValueOrDefault(key) + 1;
            return times == 1 ? key : $"{key}-{times}";
        })];
    }

    private static int Find(IReadOnlyList<string> there, string? key)
    {
        var place = there.Index().Where(one => one.Item == key).Select(one => one.Index).DefaultIfEmpty(-1).First();
        return place >= 0 ? place : throw new ConflictException();
    }

    private static List<int> Order(IReadOnlyList<string> there, IReadOnlyList<string> keys)
    {
        var places = there.Index().ToDictionary(one => one.Item, one => one.Index);
        var order = keys.Distinct().Where(places.ContainsKey).Select(key => places[key]).ToList();
        return order.Count == there.Count ? order : throw new ConflictException();
    }
}
