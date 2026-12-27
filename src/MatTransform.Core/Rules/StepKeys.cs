using MatTransform.Core.Documents;
using MatTransform.Engine.Rules;

namespace MatTransform.Core.Rules;

/// <summary>
/// Names each step of a list by what it does and not by its place. So a click still means the same step when another one was moved or removed in the meantime. Of two equal steps the
/// second one has a number behind its name; which of them goes makes no difference.
/// </summary>
public static class StepKeys
{
    private const int Length = 12;

    public static IReadOnlyList<string> Of(IReadOnlyList<Step> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        return [.. steps.Select(step =>
        {
            var key = EngineJson.HashOf(step with { Off = false })[..Length];
            var times = seen[key] = seen.GetValueOrDefault(key) + 1;
            return times == 1 ? key : $"{key}-{times}";
        })];
    }

    /// <exception cref="ConflictException">The step is gone, or somebody has changed it.</exception>
    public static int Find(IReadOnlyList<Step> steps, string? key)
    {
        var place = Of(steps).Index().Where(one => one.Item == key).Select(one => one.Index).DefaultIfEmpty(-1).First();
        return place >= 0 ? place : throw new ConflictException();
    }

    /// <summary>The places of the steps in their new order. Steps that are gone since then are left out.</summary>
    /// <exception cref="ConflictException">A step has been added or changed: nobody knows where it belongs.</exception>
    public static IReadOnlyList<int> Order(IReadOnlyList<Step> steps, IReadOnlyList<string> keys)
    {
        var places = Of(steps).Index().ToDictionary(one => one.Item, one => one.Index);
        var order = keys.Distinct().Where(places.ContainsKey).Select(key => places[key]).ToList();
        return order.Count == steps.Count ? order : throw new ConflictException();
    }
}
