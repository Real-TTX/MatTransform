using MatTransform.Core;
using MatTransform.Core.Bench;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Targets;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Deliveries;

/// <summary>What a calculation needs, and what belongs to it.</summary>
/// <param name="Rules">All saved rules, also those the profile does not use.</param>
internal sealed record PreparedRun(RunInput Input, Target Target, IReadOnlyDictionary<string, RuleName> Rules);

/// <summary>Brings together what a profile speaks of: the fields and outputs of its target, and the saved rules, all as they are at this moment.</summary>
public sealed class RunInputs(AppDbContext db, FixedSettings settings)
{
    /// <exception cref="NotFoundException">The target is gone.</exception>
    internal async Task<PreparedRun> BuildAsync(ProfileContent content, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(content);
        var target = await db.Targets.AsNoTracking().SingleOrDefaultAsync(x => x.Key == content.Target, cancel) ?? throw new NotFoundException();
        var outputs = await db.Outputs.AsNoTracking().Where(x => x.TargetId == target.Id && content.Outputs.Contains(x.Key)).OrderBy(x => x.Place).ToListAsync(cancel);
        var names = await db.Rules.Select(x => new { x.Key, x.Name, x.Stage }).ToDictionaryAsync(x => x.Key, x => new RuleName(x.Name, x.Stage), cancel);
        var used = ProfileCheck.RulesOf(content.Profile);
        var rules = used.Count == 0 ? [] : await db.Rules.AsNoTracking().Where(x => used.Contains(x.Key)).Select(x => new { x.Key, x.Content }).ToListAsync(cancel);

        var fields = target.Fields.ForEngine();
        var gone = ProfileCheck.Gone(content, fields, names.Keys, [.. outputs.Select(output => output.Key)]).Fields;
        var profile = content.Profile with { TimeZone = settings.TimeZone, Fields = [.. content.Profile.Fields.Where(field => !gone.Contains(field.FieldId))] };
        var input = new RunInput(profile, fields, rules.ToDictionary(rule => rule.Key, rule => rule.Content), used.Where(names.ContainsKey).ToDictionary(key => key, key => names[key].Name),
            [.. outputs.Select(output => new RunOutput(output.Key, output.Name, output.Content))], gone);
        return new PreparedRun(input, target, names);
    }
}
