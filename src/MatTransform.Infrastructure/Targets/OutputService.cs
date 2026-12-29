using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Common;
using MatTransform.Core.Documents;
using MatTransform.Core.Log;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Core.Targets;
using MatTransform.Engine.Mapping;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Log;
using MatTransform.Infrastructure.Profiles;
using MatTransform.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Targets;

/// <summary>An output for its form.</summary>
/// <param name="TargetId">The number of the target.</param>
/// <param name="Target">Its name.</param>
/// <param name="Fields">All fields there are to choose from.</param>
/// <param name="Seen">What the form carries along.</param>
public sealed record OutputView(long TargetId, string Target, FieldList Fields, OutputInput Input, string Seen)
{
    /// <summary>The profiles that make this file. As long as there are some it cannot be deleted.</summary>
    public IReadOnlyList<NamedProfile> UsedBy { get; init; } = [];
}

/// <summary>The files that come out of a target.</summary>
public sealed class OutputService(AppDbContext db, LogWriter log, FixedSettings settings, TimeProvider clock)
{
    /// <param name="id">Nothing for a new output: it begins with the fields that everybody needs.</param>
    public async Task<OutputView> GetAsync(Person actor, long targetId, long? id, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var target = await db.Targets.AsNoTracking().SingleOrDefaultAsync(x => x.Id == targetId, cancel) ?? throw new NotFoundException();
        if (id is null)
        {
            return new OutputView(target.Id, target.Name, target.Fields, new OutputInput { Fields = FirstFields(target.Fields.ForEngine()) }, "");
        }

        var output = await db.Outputs.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.TargetId == targetId, cancel) ?? throw new NotFoundException();
        return new OutputView(target.Id, target.Name, target.Fields, OutputInput.Of(output, target.Fields.ForEngine()), output.Seen()) { UsedBy = Uses.ProfilesOf(output, await ProfileLines.AllAsync(db, cancel)) };
    }

    /// <param name="id">Nothing for a new output.</param>
    /// <returns>The key of the output.</returns>
    /// <exception cref="RuleException">The settings do not work, or there is one with this name.</exception>
    public async Task<string> SaveAsync(Person actor, long targetId, long? id, OutputInput input, string seen, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var key = "";
        await ChangeAsync(actor, targetId, async target =>
        {
            var output = id is { } known ? await FindAsync(targetId, known, seen, cancel) : await NewAsync(targetId, cancel);
            key = output.Key;
            var name = Typed.Name(input.Name);
            var fields = target.Fields.ForEngine();
            var content = input.Read(fields) with { Name = name };
            _ = Try(content, fields, actor);
            Typed.Demand(content);
            (output.Name, output.NameKey, output.Description, output.Content) = (name, NameKey.Of(name), Typed.Line(input.Description, Limits.Description, nameof(input.Description)), content);
            if (db.ChangeTracker.HasChanges())
            {
                log.Add(id is null ? LogAction.OutputAdded : LogAction.OutputChanged, Severity.Info, actor, target.Name, name);
            }
        }, cancel);
        return key;
    }

    /// <returns>The name, for the note afterwards.</returns>
    /// <exception cref="RuleException">A profile makes this file.</exception>
    public async Task<string> DeleteAsync(Person actor, long targetId, long id, string seen, CancellationToken cancel = default)
    {
        var name = "";
        await ChangeAsync(actor, targetId, async target =>
        {
            var output = await FindAsync(targetId, id, seen, cancel);
            name = output.Name;
            if (Uses.ProfilesOf(output, await ProfileLines.AllAsync(db, cancel)) is { Count: > 0 } profiles)
            {
                throw new RuleException(profiles.Count == 1 ? "Rule.OutputInUse.One" : "Rule.OutputInUse", null, string.Join(", ", profiles.Select(one => one.Name)));
            }

            db.Outputs.Remove(output);
            log.Add(LogAction.OutputDeleted, Severity.Info, actor, target.Name, name);
        }, cancel);
        return name;
    }

    /// <param name="seen">See <see cref="SeenOrder"/>.</param>
    public Task OrderAsync(Person actor, long targetId, IReadOnlyList<string> keys, string seen, CancellationToken cancel = default) => ChangeAsync(actor, targetId, async target =>
    {
        var outputs = await db.Outputs.Where(x => x.TargetId == targetId).OrderBy(x => x.Place).ThenBy(x => x.Id).ToListAsync(cancel);
        if (SeenOrder(outputs.Select(output => output.Key)) != seen)
        {
            throw new ConflictException();
        }

        foreach (var (place, output) in TargetEdit.Sort(outputs, output => output.Key, keys).Index())
        {
            output.Place = place;
        }

        log.Add(LogAction.OutputsSorted, Severity.Info, actor, target.Name);
    }, cancel);

    /// <summary>What the list carries along.</summary>
    public static string SeenOrder(IEnumerable<string> keys) => EngineJson.HashOf(keys);

    /// <summary>The file with the first articles that went out last, or with invented ones, for a form that is still being filled in.</summary>
    /// <exception cref="RuleException">The settings do not work yet.</exception>
    public async Task<OutputPreview> PreviewAsync(Person actor, long targetId, OutputInput input, CancellationToken cancel = default)
    {
        Check(actor);
        ArgumentNullException.ThrowIfNull(input);
        var target = await db.Targets.AsNoTracking().SingleOrDefaultAsync(x => x.Id == targetId, cancel) ?? throw new NotFoundException();
        var fields = target.Fields.ForEngine();
        var output = input.Read(fields);
        var last = await db.Runs.AsNoTracking().Where(run => db.Deliveries.Any(x => x.WrittenRunId == run.Id && db.Profiles.Any(profile => profile.Id == x.ProfileId && profile.TargetId == targetId)))
            .OrderByDescending(run => run.Id).Select(run => run.Sample).FirstOrDefaultAsync(cancel);
        return last is { Rows.Count: > 0 }
            ? OutputTrial.Run(output, fields, [.. last.For(fields).Take(SampleRows.Count)], OutputTrial.SourceFile, OutputTrial.Supplier, settings.Now(clock))
            : Try(output, fields, actor);
    }

    private OutputPreview Try(Engine.Writing.Output output, IReadOnlyList<TargetField> fields, Person actor) => OutputTrial.Run(output, fields, actor.Language, settings.Now(clock));

    /// <summary>The article and what it costs.</summary>
    private static IReadOnlyList<string> FirstFields(IReadOnlyList<TargetField> fields)
    {
        var first = fields.Where(field => field.Required).Take(2).Concat(fields.Where(field => field.Type == FieldType.Money).Take(1)).Select(field => field.Id).ToList();
        return first.Count == 3 ? first : [.. fields.Take(3).Select(field => field.Id)];
    }

    private async Task<TargetOutput> NewAsync(long targetId, CancellationToken cancel)
    {
        var places = await db.Outputs.Where(x => x.TargetId == targetId).Select(x => x.Place).ToListAsync(cancel);
        return places.Count >= Limits.OutputsOfATarget
            ? throw new RuleException("Rule.TooManyOutputs", null, Limits.OutputsOfATarget)
            : db.Outputs.Add(new TargetOutput { TargetId = targetId, Place = places.Count == 0 ? 0 : places.Max() + 1 }).Entity;
    }

    private async Task<TargetOutput> FindAsync(long targetId, long id, string seen, CancellationToken cancel)
    {
        var output = await db.Outputs.SingleOrDefaultAsync(x => x.Id == id && x.TargetId == targetId, cancel) ?? throw new NotFoundException();
        return output.Seen() == seen ? output : throw new ConflictException();
    }

    private async Task ChangeAsync(Person actor, long targetId, Func<Target, Task> change, CancellationToken cancel)
    {
        Check(actor);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        await change(await TargetLock.HoldAsync(db, actor, targetId, cancel));
        await db.SaveNameAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
    }

    private static void Check(Person actor)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.EditProfiles);
    }
}
