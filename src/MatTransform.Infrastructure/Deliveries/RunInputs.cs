using MatTransform.Core;
using MatTransform.Core.Bench;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Core.Targets;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Deliveries;

/// <summary>What a calculation needs, and what belongs to it.</summary>
/// <param name="Rules">All saved rules, also those the profile does not use.</param>
/// <param name="Outputs">All outputs of the target, also those the profile does not make.</param>
internal sealed record PreparedRun(RunInput Input, Target Target, IReadOnlyDictionary<string, RuleName> Rules, IReadOnlyList<TargetOutput> Outputs)
{
    /// <summary>What the saved rules do that the profile names, before the answers were put in.</summary>
    public IReadOnlyDictionary<string, RuleContent> Named { get; init; } = new Dictionary<string, RuleContent>();

    /// <summary>What a rule for whole rows does, also a saved one that the profile does not use yet.</summary>
    public RowRule? Meant(RowRule rule) => RuleName.Meant(Rules, rule);

    /// <summary>The same by their names, for a sentence.</summary>
    public IReadOnlyList<string> GoneNames(ProfileContent content) => [.. GoneOf(content).Select(gone => gone.Name.Length > 0 ? gone.Name : gone.Id)];

    /// <summary>What speaks against a profile before its rows are looked at.</summary>
    public Examined Examine(ProfileContent content, IReadOnlyCollection<string> missingColumns, IReadOnlyCollection<string> missingRules, int damagedCharacters, bool isFirst) =>
        new(0, [.. missingColumns], [.. missingRules], GoneNames(content), damagedCharacters, Input.Outputs.Count, Input.Broken(), content.AlwaysAsk, isFirst)
        {
            GoneRuleFields = [.. Input.GoneRuleFields.Select(gone => gone.Value.Length > 0 ? gone.Value : gone.Key)],
            IsIdle = Input.IsIdle(),
        };

    /// <summary>Fields that the profile fills and the target does not have any more. One without a name was deleted before anybody remembered names.</summary>
    public IReadOnlyList<GoneField> GoneOf(ProfileContent content) =>
        [.. Input.GoneFields.Where(id => ProfileEdit.IsFilled(ProfileEdit.Of(content, id))).Select(id => Target.Fields.Gone.FirstOrDefault(gone => gone.Id == id) ?? new GoneField(id, ""))];
}

/// <summary>Brings together what a profile speaks of: the fields and outputs of its target, and the saved rules, all as they are at this moment.</summary>
public sealed class RunInputs(AppDbContext db, FixedSettings settings)
{
    /// <exception cref="NotFoundException">The target is gone.</exception>
    internal Task<PreparedRun> BuildAsync(ProfileContent content, CancellationToken cancel) => BuildAsync(content, [], cancel);

    /// <param name="answers">What somebody has said about columns that are missing in one file.</param>
    /// <exception cref="NotFoundException">The target is gone.</exception>
    internal async Task<PreparedRun> BuildAsync(ProfileContent content, IReadOnlyList<ColumnAnswer> answers, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(content);
        var target = await db.Targets.AsNoTracking().SingleOrDefaultAsync(x => x.Key == content.Target, cancel) ?? throw new NotFoundException();
        var all = await db.Outputs.AsNoTracking().Where(x => x.TargetId == target.Id).OrderBy(x => x.Place).ThenBy(x => x.Id).ToListAsync(cancel);
        var outputs = all.Where(output => content.Outputs.Contains(output.Key)).ToList();
        var whole = await db.Rules.AsNoTracking().Where(x => x.Stage == RuleStage.Rows || x.Stage == RuleStage.Result).Select(x => new { x.Key, x.Content }).ToDictionaryAsync(x => x.Key, x => x.Content.Row, cancel);
        var names = await db.Rules.Select(x => new { x.Key, x.Name, x.Stage, x.TargetId, x.Id }).ToDictionaryAsync(x => x.Key, x => new RuleName(x.Name, x.Stage, x.TargetId, whole.GetValueOrDefault(x.Key), x.Id), cancel);
        var used = ProfileCheck.RulesOf(content.Profile);
        var rules = used.Count == 0 ? [] : await db.Rules.AsNoTracking().Where(x => used.Contains(x.Key)).ToDictionaryAsync(x => x.Key, x => x.Content, cancel);
        content = ColumnAnswers.Apply(content, answers, rules);
        used = ProfileCheck.RulesOf(content.Profile);

        var fields = target.Fields.ForEngine();
        var gone = ProfileCheck.Gone(content, fields, names.Keys, [.. outputs.Select(output => output.Key)]).Fields;
        var profile = content.Profile with { TimeZone = settings.TimeZone, Fields = [.. content.Profile.Fields.Where(field => !gone.Contains(field.FieldId))] };
        var input = new RunInput(profile, fields, rules.Where(rule => used.Contains(rule.Key)).ToDictionary(), used.Where(names.ContainsKey).ToDictionary(key => key, key => names[key].Name),
            [.. outputs.Select(output => new RunOutput(output.Key, output.Name, output.Content))], gone)
        {
            Prices = [.. target.Fields.Rows.Where(row => row.Field.Type == FieldType.Money && row.Group != FieldGroup.Tiers).Select(row => row.Field.Id)],
        };
        return new PreparedRun(input with { GoneRuleFields = GoneOf(input, target.Fields) }, target, names, all) { Named = rules };
    }

    /// <summary>The fields that a rule for the result speaks of and that the target does not have any more.</summary>
    private static IReadOnlyDictionary<string, string> GoneOf(RunInput input, FieldList fields) => input.ActiveRules().Where(one => one.Place.Stage == Stage.Result).SelectMany(one => one.Rule.Names()).Distinct()
        .Where(id => fields.Find(id) is null).ToDictionary(id => id, id => fields.Gone.FirstOrDefault(gone => gone.Id == id)?.Name ?? "", StringComparer.Ordinal);
}
