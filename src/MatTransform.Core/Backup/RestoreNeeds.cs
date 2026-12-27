using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;

namespace MatTransform.Core.Backup;

/// <summary>
/// Somebody takes only some areas of a backup. What they need from the others has to be here already: a profile its target, a rule its fields. What was gone already when the backup was made is
/// not asked for, it is as gone here as it was there.
/// </summary>
internal sealed class RestoreNeeds(BackupContent file, BackupContent here, IReadOnlySet<RestoreArea> areas)
{
    /// <exception cref="RuleException">Something is missing. The message names what needs it and the area that has it.</exception>
    public void Demand()
    {
        var targets = Known(RestoreArea.Targets, here.Targets.Select(one => one.Key), file.Targets.Select(one => one.Key));
        var outputs = Known(RestoreArea.Outputs, here.Targets.SelectMany(one => one.Outputs).Select(one => one.Key), file.Targets.SelectMany(one => one.Outputs).Select(one => one.Key));
        var rules = Known(RestoreArea.Rules, here.Rules.Select(one => one.Key), file.Rules.Select(one => one.Key));
        foreach (var target in file.Targets)
        {
            var fields = Known(RestoreArea.Targets, here.Targets.FirstOrDefault(one => one.Key == target.Key)?.Fields.Rows.Select(row => row.Field.Id) ?? [], target.Fields.Rows.Select(row => row.Field.Id));
            if (Has(RestoreArea.Words))
            {
                Require(target.Name, targets, [target.Key]);
                Require(target.Name, fields, target.Words.Rows.Select(row => row.Word?.FieldId).OfType<string>());
            }

            foreach (var output in target.Outputs.Where(_ => Has(RestoreArea.Outputs)))
            {
                Require(output.Name, targets, [target.Key]);
                Require(output.Name, fields, output.Content.Fields);
            }

            foreach (var rule in file.Rules.Where(rule => rule.Target == target.Key && Has(RestoreArea.Rules)))
            {
                Require(rule.Name, targets, [target.Key]);
                Require(rule.Name, fields, rule.Content.Row?.Names() ?? []);
            }

            foreach (var profile in file.Profiles.Where(profile => profile.Content.Target == target.Key && Has(RestoreArea.Profiles)))
            {
                Require(profile.Name, targets, [target.Key]);
                Require(profile.Name, fields, profile.Content.Profile.Fields.Where(ProfileEdit.IsFilled).Select(field => field.FieldId));
                Require(profile.Name, outputs, profile.Content.Outputs);
                Require(profile.Name, rules, ProfileCheck.RulesOf(profile.Content.Profile));
            }
        }
    }

    private bool Has(RestoreArea area) => areas.Contains(area);

    /// <summary>What there will be, and what only the backup has when its area is not taken.</summary>
    private (RestoreArea Area, HashSet<string> Missing) Known(RestoreArea area, IEnumerable<string> here, IEnumerable<string> file) => (area, Has(area) ? [] : file.Except(here).ToHashSet(StringComparer.Ordinal));

    private static void Require(string who, (RestoreArea Area, HashSet<string> Missing) known, IEnumerable<string> needed)
    {
        if (needed.Any(known.Missing.Contains))
        {
            throw new RuleException("Rule.RestoreNeeds." + known.Area, null, who);
        }
    }
}
