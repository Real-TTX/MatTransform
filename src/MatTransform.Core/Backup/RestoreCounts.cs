using MatTransform.Core.Documents;

namespace MatTransform.Core.Backup;

/// <summary>Counts what a restore would do.</summary>
internal static class RestoreCounts
{
    public static IReadOnlyList<AreaCount> Of(RestorePlan plan, BackupContent file, BackupContent here, IReadOnlySet<RestoreArea> areas) =>
        [.. areas.Order().Select(area => area switch
        {
            RestoreArea.Targets => Count(area, plan.Targets, here.Targets.Count),
            RestoreArea.Outputs => Outputs(plan, file, here),
            RestoreArea.Words => Words(plan, file, here),
            RestoreArea.Rules => Count(area, plan.Rules, here.Rules.Count),
            RestoreArea.Profiles => Count(area, plan.Profiles, here.Profiles.Count),
            _ => new AreaCount(area, 0, plan.KeepDeliveries is null ? 0 : 1, file.Settings is not null && plan.KeepDeliveries is null ? 1 : 0, 0),
        })];

    private static AreaCount Count<T>(RestoreArea area, IReadOnlyList<Restored<T>> all, int here)
        where T : class
    {
        var (added, changed) = (all.Count(one => one.Before is null), all.Count(one => one is { Before: not null, IsChanged: true }));
        return new AreaCount(area, added, changed, all.Count - added - changed, here - all.Count + added);
    }

    private static AreaCount Outputs(RestorePlan plan, BackupContent file, BackupContent here)
    {
        var rows = plan.Outputs.SelectMany(one => one.Rows).ToList();
        var (added, changed) = (rows.Count(row => row.Before is null), rows.Count(row => row is { Before: not null, IsChanged: true }));
        changed = Math.Max(changed, plan.Outputs.Count(one => one.IsSorted));
        var inFile = file.Targets.Sum(target => target.Outputs.Count);
        return new AreaCount(RestoreArea.Outputs, added, changed, inFile - added - changed, here.Targets.Sum(target => target.Outputs.Count) - inFile + added);
    }

    private static AreaCount Words(RestorePlan plan, BackupContent file, BackupContent here)
    {
        var (added, changed, all, only) = (0, 0, 0, 0);
        foreach (var target in here.Targets.ExceptBy(file.Targets.Select(one => one.Key), one => one.Key))
        {
            only += Real(target.Words).Count();
        }

        foreach (var target in file.Targets)
        {
            var before = Real(here.Targets.FirstOrDefault(one => one.Key == target.Key)?.Words).ToDictionary(TargetParts.KeyOf, row => row.Word!.FieldId, StringComparer.Ordinal);
            var words = Real(target.Words).ToDictionary(TargetParts.KeyOf, row => row.Word!.FieldId, StringComparer.Ordinal);
            var (more, others) = (words.Count(word => !before.ContainsKey(word.Key)), words.Count(word => before.TryGetValue(word.Key, out var field) && field != word.Value));
            var isSorted = more + others == 0 && plan.Words.Any(one => one.Target == target.Key); // the same words in another order: the upper one wins, so that is a change
            (added, changed, all, only) = (added + more, changed + others + (isSorted ? 1 : 0), all + words.Count, only + before.Keys.Count(word => !words.ContainsKey(word)));
        }

        return new AreaCount(RestoreArea.Words, added, changed, all - added - changed, only);
    }

    private static IEnumerable<WordRow> Real(WordList? words) => words?.Rows.Where(row => row.Word is not null) ?? [];
}
