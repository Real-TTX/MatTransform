using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Bench;
using MatTransform.Core.Common;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Log;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;
using MatTransform.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Workbench;

/// <summary>The part for the rules for whole rows, and for keeping steps and rules in the collection.</summary>
public sealed partial class WorkbenchService
{
    private const int TestValues = 10;

    /// <summary>What a rule would do with rows of the file. A file that is counted quickly is asked as a whole, of any other the first rows.</summary>
    /// <param name="change">Puts the rule into the profile and says where it is.</param>
    /// <returns>Nothing while the file is not open.</returns>
    public Task<TriedRule?> TryRuleAsync(Person actor, long id, RuleStage stage, Func<ProfileContent, FieldList, (ProfileContent Content, int At)> change, CancellationToken cancel = default) =>
        TryAsync(actor, id, stage, change, RuleTrials.Run, cancel);

    /// <summary>What stands most often in a column or a field at the place of a rule, for a rule that still needs a value.</summary>
    /// <param name="key">The key of the rule in its place; nothing for a new one.</param>
    public async Task<IReadOnlyList<RuleValue>> ValuesAsync(Person actor, long id, RuleStage stage, string? key, string of, CancellationToken cancel = default)
    {
        var all = new DropWhen(new Condition(of, Comparison.IsNotEmpty));
        return await TryAsync(actor, id, stage, (content, _) => (key is null ? RuleEdit.Add(content, stage, all, out var at) : RuleEdit.Change(content, stage, key, all, out at), at), RuleTrials.Values, cancel) ?? [];
    }

    private async Task<T?> TryAsync<T>(Person actor, long id, RuleStage stage, Func<ProfileContent, FieldList, (ProfileContent Content, int At)> change, Func<SourceTable, RunInput, RulePlace, IEnumerable<SourceRow>, T> look, CancellationToken cancel)
        where T : class
    {
        Check(actor);
        var stored = await drafts.FindAsync(actor, id, cancel);
        var (content, at) = change(stored.Content, await FieldsAsync(stored.Content.Target, cancel));
        stored.Content = ProfileCheck.Normalise(content);
        var loaded = await drafts.LoadAsync(stored, cancel);
        var (input, place) = (loaded.Run.Input, new RulePlace(stage.ForEngine(), at));
        if (loaded.File is null || input.Meant(input.RuleAt(place)!) is null || await TryOpenAsync(loaded.File, content.Profile.Reading, Long, cancel) is not { } rented)
        {
            return null;
        }

        using (rented)
        {
            var file = rented.File;
            return file.RowCount <= SoonCounted ? await file.ReadAsync(table => look(table, input, place, table.Rows()), cancel) : file.Look(table => look(table, input, place, file.Start));
        }
    }

    /// <summary>Adds a rule where it belongs, or puts it in the place of another one.</summary>
    /// <param name="key">The key of the one that is changed; nothing for a new one.</param>
    /// <param name="read">Makes the rule, with the fields of the target.</param>
    /// <returns>The place it has got.</returns>
    /// <exception cref="ConflictException">Somebody else has changed something in the meantime.</exception>
    public async Task<int> PutRuleAsync(Person actor, long id, int revision, RuleStage stage, string? key, Func<FieldList, RowRule> read, CancellationToken cancel = default)
    {
        Check(actor);
        ArgumentNullException.ThrowIfNull(read);
        var at = 0;
        await drafts.ChangeAsync(actor, id, revision, async draft =>
        {
            var run = (await drafts.LoadAsync(draft, cancel)).Run;
            var rule = read(run.Target.Fields);
            draft.Content = key is null ? RuleEdit.Add(draft.Content, stage, rule, out at, run.Meant) : RuleEdit.Change(draft.Content, stage, key, rule, out at);
        }, cancel);
        return at;
    }

    /// <summary>Keeps the steps of a field as a rule. In their place stands the one step that uses it.</summary>
    /// <exception cref="RuleException">There is no name or somebody has taken it, or one of the steps only works in this file.</exception>
    public Task KeepStepsAsync(Person actor, long id, int revision, string field, string? name, CancellationToken cancel = default) => KeepAsync(actor, id, revision, name, async draft =>
    {
        var mapping = ProfileEdit.Of(draft.Content, field);
        var rule = new SavedRule { Stage = RuleStage.Field, Content = RuleCheck.Demand(new RuleContent(mapping.Steps), RuleStage.Field, actor.Language) };
        var column = (await FoundAsync(await drafts.LoadAsync(draft, cancel), cancel))?.Columns.FirstOrDefault(column => column.Name == mapping.Column);
        rule.TestValues = column is { Samples.Count: > 0 } ? string.Join('\n', column.Samples.Take(TestValues).Select(sample => CleanText.Line(EngineText.Of(actor.Language, sample)))) : null;
        return (rule, content => ProfileEdit.Keep(content, field, rule.Key));
    }, cancel);

    /// <summary>Keeps a rule for rows in the collection, and the profile uses it from there.</summary>
    /// <param name="key">The key of the rule in its list.</param>
    /// <exception cref="RuleException">There is no name, or somebody has taken it.</exception>
    public async Task KeepRuleAsync(Person actor, long id, int revision, RuleStage stage, string key, string? name, CancellationToken cancel = default)
    {
        Check(actor);
        var target = stage == RuleStage.Result ? (await drafts.FindAsync(actor, id, cancel)).Content.Target : null;
        var held = await db.Targets.Where(x => x.Key == target).Select(x => (long?)x.Id).SingleOrDefaultAsync(cancel);
        await KeepAsync(actor, id, revision, name, draft =>
        {
            var rules = RuleEdit.Of(draft.Content.Profile, stage);
            var rule = new SavedRule { Stage = stage, TargetId = held, Content = RuleCheck.Demand(new RuleContent(Row: rules[StepKeys.Find(rules, key)]), stage, actor.Language) };
            return target is null || (held is not null && draft.Content.Target == target)
                ? Task.FromResult<(SavedRule, Func<ProfileContent, ProfileContent>)>((rule, content => RuleEdit.Change(content, stage, key, new SavedRowRule(rule.Key), out _)))
                : throw new ConflictException();
        }, cancel, held);
    }

    /// <summary>The rule and the profile that uses it are stored together or not at all.</summary>
    /// <param name="target">The target that the rule belongs to.</param>
    private Task KeepAsync(Person actor, long id, int revision, string? name, Func<ProfileDraft, Task<(SavedRule Rule, Func<ProfileContent, ProfileContent> Use)>> make, CancellationToken cancel, long? target = null)
    {
        Check(actor);
        return drafts.ChangeAsync(actor, id, revision, async draft =>
        {
            var called = Typed.Name(name, "Rule.RuleName");
            var (rule, use) = await make(draft);
            (rule.Name, rule.NameKey) = (called, NameKey.Of(called));
            db.Rules.Add(rule);
            log.Add(LogAction.RuleAdded, Severity.Info, actor, called);
            await db.SaveNameAsync(cancel);
            draft.Content = use(draft.Content);
        }, cancel, target);
    }
}
