using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Common;
using MatTransform.Core.Documents;
using MatTransform.Core.Log;
using MatTransform.Core.Rights;
using MatTransform.Core.Rules;
using MatTransform.Core.Targets;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Engine.Rules;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Log;
using MatTransform.Infrastructure.Profiles;
using MatTransform.Infrastructure.Targets;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Rules;

/// <param name="Steps">How many there are; none for a rule for whole rows.</param>
/// <param name="Target">The name of the target it belongs to.</param>
/// <param name="Rule">What it does with whole rows.</param>
/// <param name="Fields">What the fields of the target are called, for a rule for the result.</param>
public sealed record RuleLine(long Id, string Name, RuleStage Stage, int Steps, string? Target, RowRule? Rule, IReadOnlyDictionary<string, RuleField> Fields);

/// <summary>A rule for its form.</summary>
/// <param name="Uses">The suppliers and rules that use it. What it works on cannot change then.</param>
public sealed record RuleView(long Id, string Name, RuleStage Stage, string? Description, RuleContent Content, string? TestValues, uint Version, long? TargetId, IReadOnlyList<string> Uses);

/// <summary>Steps, or a rule for whole rows, that are built once and used in many profiles.</summary>
public sealed class RuleService(AppDbContext db, LogWriter log)
{
    public async Task<IReadOnlyList<RuleLine>> ListAsync(Person actor, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var lines = await db.Database.SqlQuery<StoredLine>($"""
            select rule."Id", rule."Name", rule."Stage", coalesce(json_array_length(rule."Content"->'steps'), 0) as "Steps", rule."TargetId", rule."Content"->>'row' as "Row"
            from "SavedRule" rule order by rule."Name", rule."Id"
            """).ToListAsync(cancel);
        var used = lines.Select(line => line.TargetId).OfType<long>().Distinct().ToList();
        var targets = used.Count == 0 ? [] : await db.Targets.AsNoTracking().Where(x => used.Contains(x.Id)).Select(x => new { x.Id, x.Name, x.Fields })
            .ToDictionaryAsync(x => x.Id, x => (x.Name, Fields: RuleTerms.Of([.. x.Fields.Rows.Select(row => row.Field)], x.Fields.Gone)), cancel);
        return [.. lines.Select(line =>
        {
            var (target, fields) = line.TargetId is { } its && targets.TryGetValue(its, out var known) ? known : (null, new Dictionary<string, RuleField>());
            return new RuleLine(line.Id, line.Name, line.Stage, line.Steps, target, line.Row is null ? null : EngineJson.Read<RowRule>(line.Row), fields);
        })];
    }

    private sealed record StoredLine(long Id, string Name, RuleStage Stage, int Steps, long? TargetId, string? Row);

    public async Task<RuleView> GetAsync(Person actor, long id, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var rule = await db.Rules.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancel) ?? throw new NotFoundException();
        return new RuleView(rule.Id, rule.Name, rule.Stage, rule.Description, rule.Content, rule.TestValues, rule.Version, rule.TargetId, await UsedByAsync(rule, cancel));
    }

    /// <param name="id">Nothing for a new rule.</param>
    /// <returns>How many profiles calculate with it from now on.</returns>
    /// <exception cref="ConflictException">Somebody else has changed the rule in the meantime.</exception>
    /// <exception cref="RuleException">Something is missing, or a profile uses the rule and it is to work on something else.</exception>
    public async Task<int> SaveAsync(Person actor, long? id, RuleInput input, CancellationToken cancel = default)
    {
        Check(actor);
        ArgumentNullException.ThrowIfNull(input);
        var name = Typed.Name(input.Name, "Rule.RuleName");
        var description = Typed.Line(input.Description, Limits.Description, nameof(input.Description));
        var tests = Typed.Exactly(input.TestValues, nameof(input.TestValues), Limits.TestValues);
        var content = RuleCheck.Demand(input.Content, input.Stage, actor.Language);

        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var target = await TargetAsync(actor, input, content, cancel);
        var rule = id is { } known ? await HoldAsync(actor, known, cancel) : db.Rules.Add(new SavedRule()).Entity;
        var profiles = 0;
        if (id is not null)
        {
            db.Entry(rule).Property(x => x.Version).OriginalValue = input.Version;
            var uses = await UsedByAsync(rule, cancel);
            profiles = Uses.ProfilesOf(rule, await ProfileLines.AllAsync(db, cancel)).Count;
            if (uses.Count > 0 && (rule.Stage != input.Stage || rule.TargetId != target))
            {
                throw new RuleException("Rule.RuleInUse", nameof(input.Stage), string.Join(", ", uses));
            }
        }

        (rule.Name, rule.NameKey, rule.Description, rule.Stage, rule.TargetId, rule.Content, rule.TestValues) = (name, NameKey.Of(name), description, input.Stage, target, content, tests.Length == 0 ? null : tests);
        if (db.ChangeTracker.HasChanges())
        {
            log.Add(id is null ? LogAction.RuleAdded : LogAction.RuleChanged, Severity.Info, actor, name);
        }

        await db.SaveNameAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
        return profiles;
    }

    /// <summary>The target that a rule for the result belongs to. It is held, so that no field goes that the rule needs.</summary>
    private async Task<long?> TargetAsync(Person actor, RuleInput input, RuleContent content, CancellationToken cancel)
    {
        if (input.Stage != RuleStage.Result)
        {
            return null;
        }

        var target = await TargetLock.HoldAsync(db, actor, input.TargetId ?? throw new RuleException("Rule.TargetMissing", nameof(input.TargetId)), cancel);
        return content.Row!.Names().All(field => target.Fields.Find(field) is not null) ? target.Id : throw new RuleException("Rule.FieldMissing", "Of");
    }

    /// <returns>The name, for the note afterwards.</returns>
    /// <exception cref="RuleException">Somebody still uses the rule.</exception>
    public async Task<string> DeleteAsync(Person actor, long id, CancellationToken cancel = default)
    {
        Check(actor);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var rule = await HoldAsync(actor, id, cancel);
        if (await UsedByAsync(rule, cancel) is { Count: > 0 } names)
        {
            throw new RuleException("Rule.RuleInUse", null, string.Join(", ", names));
        }

        db.Rules.Remove(rule);
        log.Add(LogAction.RuleDeleted, Severity.Info, actor, rule.Name);
        await db.SaveChangesAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
        return rule.Name;
    }

    /// <summary>What the steps make of typed values.</summary>
    /// <exception cref="RuleException">The steps cannot run.</exception>
    public static IReadOnlyList<ProbedValue> Probe(Person actor, RuleStage stage, RuleContent content, string? testValues)
    {
        Check(actor);
        ArgumentNullException.ThrowIfNull(content);
        var steps = content.Steps is { Count: 0 } none ? none : RuleCheck.Demand(content, stage, actor.Language).Steps!;
        return RuleProbe.Run(steps, stage, RuleProbe.Lines(Typed.Exactly(testValues, nameof(RuleInput.TestValues), Limits.TestValues)));
    }

    /// <summary>What one step makes of typed values, where it stands or would stand.</summary>
    /// <param name="at">The place of the step it replaces; nothing for a new one.</param>
    /// <param name="first">The value that is looked at first.</param>
    /// <exception cref="RuleException">The steps cannot run.</exception>
    public static IReadOnlyList<TriedValue> Try(Person actor, RuleStage stage, RuleContent content, Step step, int? at, int first, string? testValues)
    {
        Check(actor);
        ArgumentNullException.ThrowIfNull(content);
        var old = content.Steps ?? [];
        var steps = at is null ? StepCatalog.Add(old, step) : [.. old.Select((other, place) => place == at ? step : other)];
        RuleCheck.Demand(new RuleContent(steps), stage, actor.Language);
        var place = at ?? steps.Index().First(one => ReferenceEquals(one.Item, step)).Index;
        var lines = RuleProbe.Lines(Typed.Exactly(testValues, nameof(RuleInput.TestValues), Limits.TestValues));
        return RuleProbe.Try(steps, place, stage, [.. lines.Skip(first).Take(1), .. lines.Take(first), .. lines.Skip(first + 1)]);
    }

    /// <summary>The names of the suppliers and rules that use this one.</summary>
    private async Task<IReadOnlyList<string>> UsedByAsync(SavedRule rule, CancellationToken cancel) =>
    [
        .. Uses.ProfilesOf(rule, await ProfileLines.AllAsync(db, cancel)),
        .. Uses.RulesOf(rule.Key, await db.Rules.AsNoTracking().OrderBy(x => x.Name).ToListAsync(cancel)).Select(other => other.Name),
    ];

    private async Task<SavedRule> HoldAsync(Person actor, long id, CancellationToken cancel)
    {
        var rule = await db.Rules.FromSql($"""select *, xmin from "SavedRule" where "Id" = {id} for update""").SingleOrDefaultAsync(cancel) ?? throw new NotFoundException();
        await StillAllowed.DemandAsync(db, actor, Right.EditProfiles, cancel);
        return rule;
    }

    private static void Check(Person actor)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.EditProfiles);
    }
}
