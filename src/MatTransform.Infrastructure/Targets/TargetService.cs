using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Common;
using MatTransform.Core.Documents;
using MatTransform.Core.Log;
using MatTransform.Core.Rights;
using MatTransform.Core.Rules;
using MatTransform.Core.Targets;
using MatTransform.Engine.Writing;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Log;
using MatTransform.Infrastructure.Profiles;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Targets;

/// <param name="Outputs">The names of the files that come out.</param>
public sealed record TargetLine(long Id, string Name, int Fields, IReadOnlyList<string> Outputs);

/// <summary>A target for its pages.</summary>
/// <param name="Parts">Fields and dictionary. They know what a form has to carry along.</param>
/// <param name="Seen">The same for the form of the target itself.</param>
public sealed record TargetView(long Id, string Name, string TechnicalName, string? Description, TargetEdit Parts, IReadOnlyList<OutputLine> Outputs, string Seen);

/// <summary>Targets with their fields and their dictionary. Everybody may look at them; changing needs the right.</summary>
public sealed class TargetService(AppDbContext db, LogWriter log)
{
    public async Task<IReadOnlyList<TargetLine>> ListAsync(Person actor, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var outputs = (await OutputLines.ReadAsync(db, null, cancel)).ToLookup(output => output.TargetId, output => output.Name);
        var rows = await db.Database.SqlQuery<Row>($"""select "Id", "Name", json_array_length("Fields"->'rows') as "Fields" from "Target" order by "Name", "Id" """).ToListAsync(cancel);
        return [.. rows.Select(row => new TargetLine(row.Id, row.Name, row.Fields, [.. outputs[row.Id]]))];
    }

    public async Task<TargetView> GetAsync(Person actor, long id, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var target = await db.Targets.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancel) ?? throw new NotFoundException();
        return new TargetView(target.Id, target.Name, target.TechnicalName, target.Description, new TargetEdit(target.Fields, target.Words), await OutputLines.ReadAsync(db, id, cancel), target.SeenDetails());
    }

    /// <param name="id">Nothing for a new target.</param>
    /// <returns>The number of the target.</returns>
    public async Task<long> SaveAsync(Person actor, long? id, TargetInput input, string seen, CancellationToken cancel = default)
    {
        Check(actor);
        ArgumentNullException.ThrowIfNull(input);
        var name = Typed.Name(input.Name);
        var technical = Typed.Line(input.TechnicalName, Limits.Name, nameof(input.TechnicalName)) ?? name;
        var description = Typed.Lines(input.Description, Limits.Description, nameof(input.Description));

        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var target = id is { } known ? await TargetLock.HoldAsync(db, actor, known, cancel) : db.Targets.Add(new Target()).Entity;
        if (id is not null && target.SeenDetails() != seen)
        {
            throw new ConflictException();
        }

        (target.Name, target.NameKey, target.TechnicalName, target.Description) = (name, NameKey.Of(name), technical, description);
        if (db.ChangeTracker.HasChanges())
        {
            log.Add(id is null ? LogAction.TargetAdded : LogAction.TargetChanged, Severity.Info, actor, name);
        }

        await db.SaveNameAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
        return target.Id;
    }

    /// <summary>Fields, words and outputs go with it.</summary>
    /// <returns>The name, for the note afterwards.</returns>
    /// <exception cref="RuleException">A profile uses it.</exception>
    public async Task<string> DeleteAsync(Person actor, long id, CancellationToken cancel = default)
    {
        Check(actor);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var target = await TargetLock.HoldAsync(db, actor, id, cancel);
        if (Uses.ProfilesOf(target, await ProfileLines.AllAsync(db, cancel)) is { Count: > 0 } profiles)
        {
            throw new RuleException("Rule.TargetInUse", null, string.Join(", ", profiles));
        }

        if (Uses.RulesOf(target, await RulesAsync(cancel)) is { Count: > 0 } rules)
        {
            throw new RuleException("Rule.TargetInRules", null, string.Join(", ", rules));
        }

        db.Targets.Remove(target);
        log.Add(LogAction.TargetDeleted, Severity.Info, actor, target.Name);
        await db.SaveChangesAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
        return target.Name;
    }

    /// <param name="field">Nothing for a new field.</param>
    /// <param name="seen">What the form has carried along.</param>
    /// <returns>The field behind it, for going on there.</returns>
    /// <exception cref="RuleException">Something does not fit, or a file of the target could not be written any more.</exception>
    public async Task<string?> SaveFieldAsync(Person actor, long id, string? field, FieldInput input, string seen, CancellationToken cancel = default)
    {
        var next = (string?)null;
        await ChangeAsync(actor, id, async (target, parts) =>
        {
            var outputs = await db.Outputs.AsNoTracking().Where(x => x.TargetId == id).OrderBy(x => x.Place).ToListAsync(cancel);
            var (after, saved) = parts.SaveField(field, input, seen, actor.Language, outputs.Any(output => output.Content.Format is XmlFormat));
            if (Uses.BrokenBy(saved.Field.Id, outputs, parts.Fields, after.Fields, actor.Language) is { } broken)
            {
                throw new RuleException("Rule.NameTwiceIn", nameof(input.TechnicalName), broken.Name);
            }

            next = after.Fields.Rows.SkipWhile(row => row != saved).Skip(1).FirstOrDefault()?.Field.Id;
            if (after.SeenField(saved.Field.Id) != seen) // whoever only looks through the fields changes nothing
            {
                log.Add(field is null ? LogAction.FieldAdded : LogAction.FieldChanged, Severity.Info, actor, target.Name, saved.Field.Name);
            }

            return after;
        }, cancel);
        return next;
    }

    /// <summary>The outputs whose files have the field.</summary>
    public async Task<IReadOnlyList<string>> OutputsOfAsync(Person actor, long id, string field, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        return [.. Uses.OutputsOf(field, await db.Outputs.AsNoTracking().Where(x => x.TargetId == id).OrderBy(x => x.Place).ToListAsync(cancel)).Select(output => output.Name)];
    }

    /// <summary>The profiles that fill the field.</summary>
    public async Task<IReadOnlyList<string>> ProfilesOfAsync(Person actor, long id, string field, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var target = await db.Targets.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancel) ?? throw new NotFoundException();
        return Uses.ProfilesOf(target, field, await ProfileLines.AllAsync(db, cancel));
    }

    /// <summary>The field is missing in the outputs from then on, its words go too, and what a profile has set for it counts no more.</summary>
    /// <returns>The name, for the note afterwards.</returns>
    /// <exception cref="RuleException">An output would have no field left, or a rule needs the field.</exception>
    public async Task<string> DeleteFieldAsync(Person actor, long id, string field, string seen, CancellationToken cancel = default)
    {
        var name = "";
        await ChangeAsync(actor, id, async (target, parts) =>
        {
            var after = parts.DeleteField(field, seen);
            var outputs = await db.Outputs.Where(x => x.TargetId == id).OrderBy(x => x.Place).ToListAsync(cancel);
            if (Uses.OnlyFieldOf(field, outputs) is [var only, ..])
            {
                throw new RuleException("Rule.LastFieldOf", null, only.Name);
            }

            if (Uses.RuledBy(target, field, await RulesAsync(cancel)).Concat(Uses.RuledBy(target, field, await ProfileLines.AllAsync(db, cancel))).ToList() is { Count: > 0 } needed)
            {
                throw new RuleException("Rule.FieldInRules", null, string.Join(", ", needed));
            }

            foreach (var output in Uses.OutputsOf(field, outputs))
            {
                output.Content = output.Content.Without(field);
            }

            name = parts.Fields.Find(field)!.Field.Name;
            log.Add(LogAction.FieldDeleted, Severity.Info, actor, target.Name, name);
            return after;
        }, cancel);
        return name;
    }

    public Task OrderFieldsAsync(Person actor, long id, FieldGroup group, IReadOnlyList<string> keys, string seen, CancellationToken cancel = default) =>
        ChangeAsync(actor, id, (target, parts) => Sorted(LogAction.FieldsSorted, actor, target, parts.OrderFields(group, keys, seen)), cancel);

    /// <param name="word">Nothing for a new word.</param>
    /// <returns>The word behind it, for going on there.</returns>
    public async Task<string?> SaveWordAsync(Person actor, long id, string? word, WordInput input, string seen, CancellationToken cancel = default)
    {
        var next = (string?)null;
        await ChangeAsync(actor, id, (target, parts) =>
        {
            var (after, saved) = parts.SaveWord(word, input, seen);
            next = after.Words.Rows.SkipWhile(row => row != saved).Skip(1).FirstOrDefault(row => row.Word is not null)?.Key;
            if (after.SeenWord(saved.Key) != seen)
            {
                log.Add(word is null ? LogAction.WordAdded : LogAction.WordChanged, Severity.Info, actor, target.Name, saved.Word!.Word, after.Fields.Find(saved.Word.FieldId)!.Field.Name);
            }

            return Task.FromResult(after);
        }, cancel);
        return next;
    }

    /// <returns>The word, for the note afterwards.</returns>
    public async Task<string> DeleteWordAsync(Person actor, long id, string word, string seen, CancellationToken cancel = default)
    {
        var name = "";
        await ChangeAsync(actor, id, (target, parts) =>
        {
            var after = parts.DeleteWord(word, seen);
            name = parts.Words.Find(word)!.Word!.Word;
            log.Add(LogAction.WordDeleted, Severity.Info, actor, target.Name, name);
            return Task.FromResult(after);
        }, cancel);
        return name;
    }

    public Task OrderWordsAsync(Person actor, long id, IReadOnlyList<string> keys, string seen, CancellationToken cancel = default) =>
        ChangeAsync(actor, id, (target, parts) => Sorted(LogAction.WordsSorted, actor, target, parts.OrderWords(keys, seen)), cancel);

    private Task<TargetEdit> Sorted(LogAction action, Person actor, Target target, TargetEdit after)
    {
        log.Add(action, Severity.Info, actor, target.Name);
        return Task.FromResult(after);
    }

    private Task<List<SavedRule>> RulesAsync(CancellationToken cancel) => db.Rules.AsNoTracking().OrderBy(x => x.Name).ToListAsync(cancel);

    private async Task ChangeAsync(Person actor, long id, Func<Target, TargetEdit, Task<TargetEdit>> change, CancellationToken cancel)
    {
        Check(actor);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var target = await TargetLock.HoldAsync(db, actor, id, cancel);
        var after = await change(target, new TargetEdit(target.Fields, target.Words));
        Typed.Demand(after.Fields);
        Typed.Demand(after.Words);
        (target.Fields, target.Words) = (after.Fields, after.Words);
        await db.SaveChangesAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
    }

    private static void Check(Person actor)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.EditProfiles);
    }

    private sealed record Row(long Id, string Name, int Fields);
}
