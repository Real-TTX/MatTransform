using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Bench;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Rights;
using MatTransform.Core.Rules;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Infrastructure.Files;
using MatTransform.Infrastructure.Workbench;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Rules;

/// <summary>A delivery whose rows a rule can be tried with.</summary>
public sealed record TrialList(long Id, string FileName, string? Supplier);

/// <summary>What a saved rule for whole rows does with a delivery.</summary>
/// <param name="Lists">The newest deliveries to choose from.</param>
/// <param name="Chosen">The one that it was tried with; nothing when there is none.</param>
/// <param name="Columns">Its columns.</param>
/// <param name="Tried">Nothing without a rule, without a delivery, or when its file cannot be read.</param>
/// <param name="IsUnreadable">The file of the delivery cannot be read, or it takes too long.</param>
public sealed record RuleTrial(IReadOnlyList<TrialList> Lists, long? Chosen, IReadOnlyList<string> Columns, TriedRule? Tried, bool IsUnreadable = false);

/// <summary>A target that a rule for the result can belong to.</summary>
public sealed record RuleTarget(long Id, string Name, IReadOnlyList<TargetField> Fields, IReadOnlyList<Tier> Tiers);

/// <summary>Tries a saved rule for whole rows with the first rows of a delivery, before it is used anywhere.</summary>
public sealed class RuleTrialService(AppDbContext db, RunInputs inputs, OpenFiles files)
{
    private const int Most = 10;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    public async Task<IReadOnlyList<RuleTarget>> TargetsAsync(Person actor, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.EditProfiles);
        var targets = await db.Targets.AsNoTracking().OrderBy(x => x.Name).ThenBy(x => x.Id).Select(x => new { x.Id, x.Name, x.Fields }).ToListAsync(cancel);
        return [.. targets.Select(target => new RuleTarget(target.Id, target.Name, target.Fields.ForEngine(), RowCatalog.TiersOf(target.Fields)))];
    }

    /// <param name="target">For a rule of the result: only lists that go there have its fields.</param>
    /// <param name="rule">Nothing as long as something is still to be filled in.</param>
    /// <param name="delivery">Nothing for the newest one that has the columns of the rule.</param>
    public async Task<RuleTrial> RunAsync(Person actor, RuleStage stage, long? target, RowRule? rule, long? delivery, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.EditProfiles);
        var lists = await ListsAsync(stage, target, cancel);
        if (lists.Count == 0 || (stage == RuleStage.Result && target is null))
        {
            return new RuleTrial([], null, [], null);
        }

        var chosen = lists.FirstOrDefault(list => list.Id == delivery) ?? (stage == RuleStage.Rows && rule is not null ? await FittingAsync(lists, rule.Names(), cancel) : null) ?? lists[0];
        return await LookAsync(chosen.Id, stage, rule, (table, input, start) =>
                new RuleTrial(lists, chosen.Id, [.. table.Columns.Select(column => column.Name)], rule is null ? null : RuleTrials.Run(table, input, new RulePlace(stage.ForEngine(), 0), start)), cancel)
            ?? new RuleTrial(lists, chosen.Id, [], null, IsUnreadable: true);
    }

    /// <summary>What stands most often in a column or a field of a delivery, for a rule that still needs a value.</summary>
    public async Task<IReadOnlyList<RuleValue>> ValuesAsync(Person actor, RuleStage stage, long delivery, string of, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.EditProfiles);
        return await LookAsync(delivery, stage, new DropWhen(new Condition(of, Comparison.IsNotEmpty)), (table, input, start) => RuleTrials.Values(table, input, new RulePlace(stage.ForEngine(), 0), start), cancel) ?? [];
    }

    /// <returns>Nothing when the file cannot be read, or it takes too long.</returns>
    private async Task<T?> LookAsync<T>(long delivery, RuleStage stage, RowRule? rule, Func<SourceTable, RunInput, IReadOnlyList<SourceRow>, T> look, CancellationToken cancel)
        where T : class
    {
        var known = await db.Deliveries.AsNoTracking().SingleAsync(x => x.Id == delivery, cancel);
        var input = await InputAsync(known, stage, rule, cancel);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(Patience);
        try
        {
            var kind = input.Profile.Reading.Kind ?? known.Kind ?? FileKind.Delimited;
            using var rented = await files.RentAsync(new KnownFile(known.Id, known.FileName, kind, known.Size), input.Profile.Reading, limit.Token);
            var file = rented.File;
            return file.Look(table => look(table, input, file.Start));
        }
        catch (Exception ex) when (!cancel.IsCancellationRequested && CountFailure.Of(ex) is not null)
        {
            return null;
        }
    }

    /// <summary>The newest of the lists that has all these columns.</summary>
    private async Task<TrialList?> FittingAsync(IReadOnlyList<TrialList> lists, IReadOnlyList<string> columns, CancellationToken cancel)
    {
        var all = lists.Select(list => list.Id).ToList();
        var found = await db.Deliveries.AsNoTracking().Where(x => all.Contains(x.Id)).Select(x => new { x.Id, x.Found }).ToDictionaryAsync(x => x.Id, x => x.Found!.Columns.Select(column => column.Name).ToHashSet(StringComparer.OrdinalIgnoreCase), cancel);
        return lists.FirstOrDefault(list => columns.All(found[list.Id].Contains));
    }

    /// <summary>The newest deliveries whose rows are known.</summary>
    private async Task<IReadOnlyList<TrialList>> ListsAsync(RuleStage stage, long? target, CancellationToken cancel)
    {
        var lists = db.Deliveries.Where(x => x.Rows != null && x.Found != null);
        if (stage == RuleStage.Result)
        {
            lists = lists.Where(x => db.Profiles.Any(profile => profile.Id == x.ProfileId && profile.TargetId == target && profile.CurrentVersionId != null));
        }

        return await lists.OrderByDescending(x => x.Id).Take(Most).Select(x => new TrialList(x.Id, x.FileName, x.Supplier)).ToListAsync(cancel);
    }

    /// <summary>What the list is read with, and the rule as its only one. The fields are filled as the profile of the supplier says.</summary>
    private async Task<RunInput> InputAsync(Delivery delivery, RuleStage stage, RowRule? rule, CancellationToken cancel)
    {
        var saved = await db.Profiles.Where(x => x.Id == delivery.ProfileId).Join(db.Versions, x => x.CurrentVersionId, x => x.Id, (_, version) => version.Content).AsNoTracking().SingleOrDefaultAsync(cancel);
        IReadOnlyList<RowRule> rules = rule is null ? [] : [rule];
        if (saved is null || stage == RuleStage.Rows)
        {
            var reading = saved?.Profile.Reading ?? ProfileStart.Reading(delivery.Kind, delivery.Found);
            var profile = new Profile { Reading = reading, Numbers = saved?.Profile.Numbers, Dates = saved?.Profile.Dates, RowRules = rules };
            return new RunInput(profile, [], new Dictionary<string, RuleContent>(), new Dictionary<string, string>(), [], []);
        }

        return (await inputs.BuildAsync(saved with { Profile = saved.Profile with { ResultRules = rules } }, cancel)).Input;
    }
}
