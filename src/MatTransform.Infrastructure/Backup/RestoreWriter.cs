using MatTransform.Core.Accounts;
using MatTransform.Core.Backup;
using MatTransform.Core.Common;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Core.Targets;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Infrastructure.Profiles;
using MatTransform.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Backup;

/// <summary>Writes down what a <see cref="RestorePlan"/> says. The caller holds everything that is there, and whatever goes wrong here is taken back with its transaction.</summary>
public sealed class RestoreWriter(AppDbContext db, VersionWriter versions, RunInputs inputs, FixedSettings settings)
{
    /// <summary>No name begins with it. Two things may have exchanged their names, so all that change let go of the old ones first.</summary>
    private const string Between = "\u0001";

    internal async Task WriteAsync(Person actor, RestorePlan plan, CancellationToken cancel)
    {
        var before = await EffectsAsync(plan, cancel);
        await LetGoAsync(plan, cancel);
        await WriteTargetsAsync(plan, cancel);
        await WriteRulesAsync(plan, cancel);
        await db.SaveChangesAsync(cancel);
        await MarkAsync(plan, before, cancel);
        await WriteProfilesAsync(actor, plan, cancel); // last: whatever waits for a supplier is calculated with the new target
        if (plan.KeepDeliveries is { } keep)
        {
            (await db.Settings.SingleAsync(cancel)).KeepDeliveries = keep;
        }

        await db.SaveChangesAsync(cancel);
    }

    private static List<Restored<T>> Changed<T>(IEnumerable<Restored<T>> all)
        where T : class => [.. all.Where(one => one.IsChanged)];

    /// <summary>What the profiles do that are here and whose target, outputs or rules are restored, by the number of the profile. Their own content is as it was, before and after.</summary>
    private async Task<Dictionary<long, string>> EffectsAsync(RestorePlan plan, CancellationToken cancel)
    {
        var targets = Changed(plan.Targets).Select(one => one.After.Key).Concat(plan.Outputs.Select(one => one.Target)).ToHashSet(StringComparer.Ordinal);
        var rules = Changed(plan.Rules).Select(one => one.After.Key).ToHashSet(StringComparer.Ordinal);
        var effects = new Dictionary<long, string>();
        if (targets.Count + rules.Count > 0)
        {
            foreach (var version in await db.Versions.AsNoTracking().Where(x => db.Profiles.Any(profile => profile.CurrentVersionId == x.Id)).ToListAsync(cancel))
            {
                if (targets.Contains(version.Content.Target) || ProfileCheck.RulesOf(version.Content.Profile).Any(rules.Contains))
                {
                    effects[version.ProfileId] = (await inputs.BuildAsync(version.Content, cancel)).Input.Basis();
                }
            }
        }

        return effects;
    }

    /// <summary>Whatever does something else from now on waits for a person once, see <see cref="SupplierProfile.AskNext"/>.</summary>
    private async Task MarkAsync(RestorePlan plan, Dictionary<long, string> before, CancellationToken cancel)
    {
        var others = (await EffectsAsync(plan, cancel)).Where(one => before[one.Key] != one.Value).Select(one => one.Key).ToHashSet();
        var changed = plan.Profiles.Where(one => one.Before is { } was && !Together.DoTheSame(was.Content, one.After.Content)).Select(one => one.After.Key).ToHashSet(StringComparer.Ordinal);
        await db.Profiles.Where(x => others.Contains(x.Id) || changed.Contains(x.Key)).ForEachAsync(x => x.AskNext = plan.File.Kind, cancel);
    }

    private async Task LetGoAsync(RestorePlan plan, CancellationToken cancel)
    {
        var (targets, outputs, rules, profiles) = (Named(plan.Targets, one => one.Name, one => one.Key), Named(plan.Outputs.SelectMany(one => one.Rows), one => one.Name, one => one.Key), Named(plan.Rules, one => one.Name, one => one.Key), Named(plan.Profiles, one => one.Name, one => one.Key));
        await db.Targets.Where(x => targets.Contains(x.Key)).ForEachAsync(x => x.NameKey = Between + x.Key, cancel);
        await db.Outputs.Where(x => outputs.Contains(x.Key)).ForEachAsync(x => x.NameKey = Between + x.Key, cancel);
        await db.Rules.Where(x => rules.Contains(x.Key)).ForEachAsync(x => x.NameKey = Between + x.Key, cancel);
        await db.Profiles.Where(x => profiles.Contains(x.Key)).ForEachAsync(x => x.NameKey = Between + x.Key, cancel);
        await db.SaveChangesAsync(cancel);

        static List<string> Named<T>(IEnumerable<Restored<T>> all, Func<T, string> nameOf, Func<T, string> keyOf)
            where T : class => [.. all.Where(one => one.Before is { } before && nameOf(before) != nameOf(one.After)).Select(one => keyOf(one.After))];
    }

    private async Task WriteTargetsAsync(RestorePlan plan, CancellationToken cancel)
    {
        var targets = await db.Targets.ToDictionaryAsync(target => target.Key, cancel);
        foreach (var target in Changed(plan.Targets).Select(one => one.After))
        {
            var row = targets.GetValueOrDefault(target.Key) ?? (targets[target.Key] = db.Targets.Add(new Target { Key = target.Key }).Entity);
            (row.Name, row.NameKey, row.TechnicalName, row.Description, row.Fields) = (target.Name, NameKey.Of(target.Name), target.TechnicalName, target.Description, target.Fields);
        }

        foreach (var (key, row) in targets)
        {
            var words = plan.WordsOf(key).WithDeliveriesOf(row.Words);
            row.Words = Together.AreSame(words, row.Words) ? row.Words : words;
        }

        await db.SaveChangesAsync(cancel);
        var outputs = await db.Outputs.ToDictionaryAsync(output => output.Key, cancel);
        foreach (var of in plan.Outputs)
        {
            foreach (var (place, output) in of.Rows.Index())
            {
                var row = outputs.GetValueOrDefault(output.After.Key) ?? db.Outputs.Add(new TargetOutput { Key = output.After.Key, TargetId = targets[of.Target].Id }).Entity;
                row.Place = place;
                if (output.IsChanged)
                {
                    (row.Name, row.NameKey, row.Description, row.Content) = (output.After.Name, NameKey.Of(output.After.Name), output.After.Description, output.After.Content);
                }
            }
        }
    }

    private async Task WriteRulesAsync(RestorePlan plan, CancellationToken cancel)
    {
        var rules = await db.Rules.ToDictionaryAsync(rule => rule.Key, cancel);
        var targets = await db.Targets.ToDictionaryAsync(target => target.Key, target => target.Id, cancel);
        foreach (var rule in Changed(plan.Rules).Select(one => one.After))
        {
            var row = rules.GetValueOrDefault(rule.Key) ?? db.Rules.Add(new SavedRule { Key = rule.Key }).Entity;
            (row.Name, row.NameKey, row.Description, row.Stage) = (rule.Name, NameKey.Of(rule.Name), rule.Description, rule.Stage);
            (row.TargetId, row.Content, row.TestValues) = (rule.Target is { } target ? targets[target] : null, rule.Content, rule.TestValues);
        }
    }

    private async Task WriteProfilesAsync(Person actor, RestorePlan plan, CancellationToken cancel)
    {
        var profiles = await db.Profiles.ToDictionaryAsync(profile => profile.Key, cancel);
        var targets = await db.Targets.ToDictionaryAsync(target => target.Key, target => target.Id, cancel);
        var title = VersionTitle.FromBackup(DateOnly.FromDateTime(settings.Local(plan.File.Created)));
        var added = new List<(SupplierProfile Row, BackupProfile Profile)>();
        foreach (var one in Changed(plan.Profiles))
        {
            var profile = one.After;
            if (!profiles.TryGetValue(profile.Key, out var row))
            {
                row = db.Profiles.Add(new SupplierProfile { Key = profile.Key, KnownColumns = profile.KnownColumns, FileStem = profile.FileStem, TargetId = targets[profile.Content.Target] }).Entity;
                added.Add((row, profile));
            }

            (row.Name, row.NameKey, row.Description) = (profile.Name, NameKey.Of(profile.Name), profile.Description);
        }

        await db.SaveChangesAsync(cancel);
        await AddVersionsAsync(added, cancel);
        foreach (var one in Changed(plan.Profiles).Where(one => one.Before is not null))
        {
            await ChangeAsync(actor, profiles[one.After.Key], one, targets[one.After.Content.Target], title, cancel);
        }
    }

    /// <summary>A profile that is new here brings its versions along. Who has made them is not in the backup.</summary>
    private async Task AddVersionsAsync(IReadOnlyList<(SupplierProfile Row, BackupProfile Profile)> added, CancellationToken cancel)
    {
        foreach (var some in added.Chunk(20)) // so that not all versions of all profiles are written at once
        {
            var versions = some.SelectMany(one => one.Profile.Versions.Select(version =>
                new ProfileVersion { ProfileId = one.Row.Id, Number = version.Number, Content = version.Content, Title = version.Title, CreateDate = version.Date })).ToList();
            db.Versions.AddRange(versions);
            await db.SaveChangesAsync(cancel);
            versions.ForEach(version => db.Entry(version).State = EntityState.Detached);
            foreach (var (row, _) in some)
            {
                row.CurrentVersionId = versions.Last(version => version.ProfileId == row.Id).Id;
            }
        }

        await db.SaveChangesAsync(cancel);
    }

    /// <summary>A profile that is here gets one version more, as if somebody had made it, so that its open lists are calculated anew and nobody works on with an old one.</summary>
    private async Task ChangeAsync(Person actor, SupplierProfile row, Restored<BackupProfile> one, long target, VersionTitle title, CancellationToken cancel)
    {
        if (one.Before!.Name != row.Name)
        {
            await db.Drafts.Where(x => x.ProfileId == row.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.Name, row.Name).SetProperty(x => x.NameKey, row.NameKey), cancel);
        }

        if (!Together.DoTheSame(one.Before.Content, one.After.Content))
        {
            row.TargetId = target;
            var number = await db.Versions.Where(x => x.ProfileId == row.Id).MaxAsync(x => x.Number, cancel);
            await versions.AddAsync(actor, row, one.After.Content, title, number + 1, null, cancel);
        }
    }
}
