using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Bench;
using MatTransform.Core.Common;
using MatTransform.Core.Documents;
using MatTransform.Core.Log;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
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
    public async Task<TriedRule?> TryRuleAsync(Person actor, long id, RuleStage stage, Func<ProfileContent, FieldList, (ProfileContent Content, int At)> change, CancellationToken cancel = default)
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
            return file.RowCount <= SoonCounted ? await file.ReadAsync(table => RuleTrials.Run(table, input, place, table.Rows()), cancel) : file.Look(table => RuleTrials.Run(table, input, place, file.Start));
        }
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
    public Task KeepRuleAsync(Person actor, long id, int revision, RuleStage stage, string key, string? name, CancellationToken cancel = default) => KeepAsync(actor, id, revision, name, async draft =>
    {
        var rules = RuleEdit.Of(draft.Content.Profile, stage);
        var target = stage == RuleStage.Result ? await db.Targets.Where(x => x.Key == draft.Content.Target).Select(x => (long?)x.Id).SingleAsync(cancel) : null;
        var rule = new SavedRule { Stage = stage, TargetId = target, Content = RuleCheck.Demand(new RuleContent(Row: rules[StepKeys.Find(rules, key)]), stage, actor.Language) };
        return (rule, content => RuleEdit.Change(content, stage, key, new SavedRowRule(rule.Key), out _));
    }, cancel);

    /// <summary>The rule and the profile that uses it are stored together or not at all.</summary>
    private Task KeepAsync(Person actor, long id, int revision, string? name, Func<ProfileDraft, Task<(SavedRule Rule, Func<ProfileContent, ProfileContent> Use)>> make, CancellationToken cancel)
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
        }, cancel);
    }
}
