using MatTransform.Core.Common;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;

namespace MatTransform.Core.Backup;

/// <summary>
/// What becomes of an installation when a backup is restored. Everything is known by its key. What is only here stays, so nothing is ever deleted, and what comes out is compared with what is
/// here: when both are the same nothing is done, however often the same backup comes.
/// </summary>
public sealed class RestorePlan
{
    private readonly BackupContent _file;
    private readonly BackupContent _here;
    private readonly IReadOnlySet<RestoreArea> _areas;
    private readonly IReadOnlyCollection<string> _begun;

    private RestorePlan(BackupContent file, BackupContent here, IReadOnlySet<RestoreArea> areas, IReadOnlyCollection<string> begun)
    {
        (_file, _here, _areas, _begun) = (file, here, areas, begun);
        Profiles = PlanProfiles();
        Targets = PlanTargets();
        Words = PlanWords();
        Outputs = PlanOutputs();
        Rules = PlanRules();
        Keep = file.Settings is { } then && here.Settings is { } now ? new KeepCompared(now.KeepDeliveries, then.KeepDeliveries) : null;
        KeepDeliveries = Has(RestoreArea.Settings) && Keep is { IsLower: false } keep && keep.Here != keep.File ? keep.File : null;
        Rivals = [.. FindRivals()];
        new RestoreNeeds(file, here, areas).Demand();
    }

    public static IReadOnlySet<RestoreArea> AllAreas { get; } = Enum.GetValues<RestoreArea>().ToHashSet();

    /// <summary>The targets with their fields. Their words and outputs are those in <see cref="Words"/> and <see cref="Outputs"/>.</summary>
    public IReadOnlyList<Restored<BackupTarget>> Targets { get; }
    public IReadOnlyList<RestoredWords> Words { get; }
    public IReadOnlyList<RestoredOutputs> Outputs { get; }
    public IReadOnlyList<Restored<BackupRule>> Rules { get; }
    public IReadOnlyList<Restored<BackupProfile>> Profiles { get; }

    /// <summary>Nothing when it stays as it is.</summary>
    public int? KeepDeliveries { get; }

    /// <summary>Nothing when the backup does not say it.</summary>
    public KeepCompared? Keep { get; }

    /// <summary>
    /// Suppliers here whose lists fit a new profile just as well. Nobody can tell the two apart from then on, so their lists wait for somebody to choose. That is so when the profile of the same supplier
    /// was made on another installation, where it has another key.
    /// </summary>
    public IReadOnlyList<string> Rivals { get; }

    /// <summary>What the page shows, for the areas that were asked for.</summary>
    public IReadOnlyList<AreaCount> Counts { get; private set; } = [];

    /// <summary>The backup itself: how it was made and what is in it.</summary>
    public BackupContent File => _file;

    /// <summary>Names all that would change, with what it is now. Another one means that somebody has changed something in the meantime.</summary>
    public string Seen => EngineJson.HashOf(new
    {
        Targets = Changes(Targets), Words, Outputs = Outputs.Select(one => new { one.Target, Rows = Changes(one.Rows), one.IsSorted }), Rules = Changes(Rules),
        Profiles = Changes(Profiles).Select(one => new { After = one.After with { Versions = [.. one.After.Versions.TakeLast(1)] }, one.Before }), Keep, Counts,
    });

    /// <param name="here">All of this installation, each profile with its current version.</param>
    /// <param name="begun">Suppliers for whom somebody is making a profile at the moment. Their names are taken as well.</param>
    /// <exception cref="RuleException">The two do not fit together, or an area is missing that another one needs.</exception>
    public static RestorePlan Of(BackupContent file, BackupContent here, IReadOnlySet<RestoreArea> areas, IReadOnlyCollection<string> begun)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(here);
        var plan = new RestorePlan(file, here, areas, begun);
        plan.Counts = RestoreCounts.Of(plan, file, here, areas);
        return plan;
    }

    /// <summary>All words of a target after the restore, also when nothing of it is in the backup.</summary>
    public WordList WordsOf(string target) => Words.FirstOrDefault(one => one.Target == target)?.After ?? WordsHere(target);

    private IEnumerable<string> FindRivals()
    {
        var added = Profiles.Where(one => one.Before is null).Select((one, place) => new KnownSupplier(place + 1, one.After.KnownColumns, one.After.FileStem)).ToList();
        foreach (var profile in _here.Profiles.Where(_ => added.Count > 0))
        {
            var known = new KnownSupplier(0, profile.KnownColumns, profile.FileStem);
            if (Finds([known]) && !Finds([known, .. added]))
            {
                yield return profile.Name;
            }

            bool Finds(IReadOnlyList<KnownSupplier> all) => ImportMatcher.Find(profile.KnownColumns, profile.FileStem ?? "", all) == known;
        }
    }

    private bool Has(RestoreArea area) => _areas.Contains(area);

    private static List<Restored<T>> Changes<T>(IEnumerable<Restored<T>> all)
        where T : class => [.. all.Where(one => one.IsChanged)];

    private List<Restored<BackupTarget>> PlanTargets()
    {
        if (!Has(RestoreArea.Targets))
        {
            return [];
        }

        var names = FreeNames.Of(_file.Targets.Select(one => (one.Key, one.Name)), _here.Targets.ExceptBy(_file.Targets.Select(one => one.Key), one => one.Key).Select(one => one.Name));
        return [.. _file.Targets.Select(target =>
        {
            var before = _here.Targets.FirstOrDefault(one => one.Key == target.Key);
            var after = target with { Name = names[target.Key], Fields = TargetParts.Merge(target, before), Words = before?.Words ?? WordList.New, Outputs = before?.Outputs ?? [] };
            return new Restored<BackupTarget>(after, before, before is null || !Together.AreSame(before, after));
        })];
    }

    private List<RestoredWords> PlanWords() => !Has(RestoreArea.Words) ? []
        : [.. _file.Targets.Select(target => new RestoredWords(target.Key, TargetParts.Merge(target.Words, WordsHere(target.Key), SupplierNames()))).Where(words => !Together.AreSame(words.After, WordsHere(words.Target)))];

    private WordList WordsHere(string target) => Renamed(_here.Targets.FirstOrDefault(one => one.Key == target)?.Words ?? WordList.New);

    /// <summary>The words with the name that a supplier has from now on, as it is when somebody types a new name.</summary>
    private WordList Renamed(WordList words)
    {
        var names = Profiles.Where(one => one.Before is { } before && before.Name != one.After.Name).ToDictionary(one => one.Before!.Name, one => one.After.Name, StringComparer.Ordinal);
        return names.Count == 0 || !words.Rows.Any(row => row.LearnedFrom is { } from && names.ContainsKey(from)) ? words
            : new WordList([.. words.Rows.Select(row => row.LearnedFrom is { } from && names.TryGetValue(from, out var name) ? row with { LearnedFrom = name } : row)]);
    }

    /// <summary>What the suppliers are called here from whose lists the words of the backup were learned.</summary>
    private Dictionary<string, string> SupplierNames()
    {
        var here = _here.Profiles.ToDictionary(one => one.Key, one => one.Name, StringComparer.Ordinal);
        var after = Profiles.ToDictionary(one => one.After.Key, one => one.After.Name, StringComparer.Ordinal);
        return _file.Profiles.ToDictionary(one => one.Name, one => after.GetValueOrDefault(one.Key) ?? here.GetValueOrDefault(one.Key) ?? one.Name, StringComparer.Ordinal);
    }

    private List<RestoredOutputs> PlanOutputs() => !Has(RestoreArea.Outputs) ? [] : [.. _file.Targets.Select(target => TargetParts.Outputs(target, _here)).Where(one => one.IsSorted || one.Rows.Any(row => row.IsChanged))];

    private List<Restored<BackupRule>> PlanRules()
    {
        if (!Has(RestoreArea.Rules))
        {
            return [];
        }

        var names = FreeNames.Of(_file.Rules.Select(one => (one.Key, one.Name)), _here.Rules.ExceptBy(_file.Rules.Select(one => one.Key), one => one.Key).Select(one => one.Name));
        return [.. _file.Rules.Select(rule =>
        {
            var before = _here.Rules.FirstOrDefault(one => one.Key == rule.Key);
            var after = rule with { Name = names[rule.Key], TestValues = rule.TestValues ?? before?.TestValues };
            return new Restored<BackupRule>(after, before, before is null || !Together.AreSame(before, after));
        })];
    }

    private List<Restored<BackupProfile>> PlanProfiles()
    {
        if (!Has(RestoreArea.Profiles))
        {
            return [];
        }

        var names = FreeNames.Of(_file.Profiles.Select(one => (one.Key, one.Name)), _here.Profiles.ExceptBy(_file.Profiles.Select(one => one.Key), one => one.Key).Select(one => one.Name).Concat(_begun));
        var here = _here.Profiles.ToDictionary(one => one.Key, StringComparer.Ordinal);
        return [.. _file.Profiles.Select(profile =>
        {
            var before = here.GetValueOrDefault(profile.Key);
            var after = profile with { Name = names[profile.Key] };
            return new Restored<BackupProfile>(after, before, before is null || before.Name != after.Name || before.Description != after.Description || !Together.DoTheSame(before.Content, after.Content));
        })];
    }
}
