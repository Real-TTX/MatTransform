using MatTransform.Core.Documents;

namespace MatTransform.Core.Backup;

/// <summary>Counts what a restore would do, and names it.</summary>
internal static class RestoreCounts
{
    public static IReadOnlyList<AreaCount> Of(RestorePlan plan, BackupContent file, BackupContent here, IReadOnlySet<RestoreArea> areas) =>
        [.. areas.Order().Select(area => area switch
        {
            RestoreArea.Targets => Count(area, plan.Targets, here.Targets.Count, target => target.Name),
            RestoreArea.Outputs => Outputs(plan, file, here),
            RestoreArea.Words => Words(plan, file, here),
            RestoreArea.Rules => Count(area, plan.Rules, here.Rules.Count, rule => rule.Name),
            RestoreArea.Profiles => Count(area, plan.Profiles, here.Profiles.Count, profile => profile.Name),
            _ => plan.Keep is not { } keep ? new AreaCount(area, 0, 0, 0, 0) : new AreaCount(area, 0, plan.KeepDeliveries is null ? 0 : 1, plan.KeepDeliveries is null ? 1 : 0, 0),
        })];

    private static AreaCount Count<T>(RestoreArea area, IReadOnlyList<Restored<T>> all, int here, Func<T, string> nameOf)
        where T : class
    {
        var (added, changed) = (Names(all.Where(one => one.Before is null)), Names(all.Where(one => one is { Before: not null, IsChanged: true })));
        return new AreaCount(area, added.Count, changed.Count, all.Count - added.Count - changed.Count, here - all.Count + added.Count) { NewNames = added, ChangedNames = changed };

        List<string> Names(IEnumerable<Restored<T>> some) => [.. some.Select(one => nameOf(one.After))];
    }

    private static AreaCount Outputs(RestorePlan plan, BackupContent file, BackupContent here)
    {
        var rows = plan.Outputs.SelectMany(one => one.Rows).ToList();
        var added = rows.Where(row => row.Before is null).Select(row => row.After.Name).ToList();
        var changed = rows.Where(row => row is { Before: not null, IsChanged: true }).Select(row => row.After.Name).ToList();
        var sorted = plan.Outputs.Where(one => one.IsSorted).Select(one => file.Targets.First(target => target.Key == one.Target).Name).ToList();
        changed = changed.Count >= sorted.Count ? changed : sorted; // another order alone is a change of the target
        var inFile = file.Targets.Sum(target => target.Outputs.Count);
        return new AreaCount(RestoreArea.Outputs, added.Count, changed.Count, inFile - added.Count - changed.Count, here.Targets.Sum(target => target.Outputs.Count) - inFile + added.Count) { NewNames = added, ChangedNames = changed };
    }

    private static AreaCount Words(RestorePlan plan, BackupContent file, BackupContent here)
    {
        var (added, changed, all, only) = (new List<string>(), new List<string>(), 0, 0);
        foreach (var target in here.Targets.ExceptBy(file.Targets.Select(one => one.Key), one => one.Key))
        {
            only += Real(target.Words).Count();
        }

        foreach (var target in file.Targets)
        {
            var before = Real(here.Targets.FirstOrDefault(one => one.Key == target.Key)?.Words).ToDictionary(TargetParts.KeyOf, row => row.Word!.FieldId, StringComparer.Ordinal);
            var words = Real(target.Words).ToDictionary(TargetParts.KeyOf, row => row.Word!, StringComparer.Ordinal);
            var more = words.Where(word => !before.ContainsKey(word.Key)).Select(word => word.Value.Word).ToList();
            var others = words.Where(word => before.TryGetValue(word.Key, out var field) && field != word.Value.FieldId).Select(word => word.Value.Word).ToList();
            if (more.Count + others.Count == 0 && plan.Words.Any(one => one.Target == target.Key)) // the same words in another order: the upper one wins, so that is a change
            {
                others.Add(target.Name);
            }

            added.AddRange(more);
            changed.AddRange(others);
            (all, only) = (all + words.Count, only + before.Keys.Count(word => !words.ContainsKey(word)));
        }

        return new AreaCount(RestoreArea.Words, added.Count, changed.Count, Math.Max(0, all - added.Count - changed.Count), only) { NewNames = added, ChangedNames = changed };
    }

    private static IEnumerable<WordRow> Real(WordList? words) => words?.Rows.Where(row => row.Word is not null) ?? [];
}
