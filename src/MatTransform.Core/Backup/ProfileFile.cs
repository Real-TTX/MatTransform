using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Engine.Mapping;

namespace MatTransform.Core.Backup;

/// <summary>
/// One profile with what it needs, to give it to another installation. Nothing travels along that the person has not seen in the profile: no words that the lists of other suppliers have taught,
/// none typed by hand that fit no column of this one, no values that a rule was tried with, no outputs and rules that it does not use, no names of fields that are gone, and none of its older versions.
/// </summary>
public static class ProfileFile
{
    /// <param name="all">All of the installation, this profile with its current version.</param>
    public static BackupContent Of(BackupContent all, BackupProfile profile)
    {
        ArgumentNullException.ThrowIfNull(all);
        ArgumentNullException.ThrowIfNull(profile);
        var content = profile.Content;
        var used = ProfileCheck.RulesOf(content.Profile);
        var target = all.Targets.Single(one => one.Key == content.Target);
        var current = profile.Versions[^1];
        var columns = profile.KnownColumns.Concat(content.Profile.Fields.Select(field => field.Column).OfType<string>()).Distinct(StringComparer.Ordinal).ToList();
        var fields = target.Fields.ForEngine();
        return new BackupContent(BackupKind.Profile, all.Created,
            [target with
            {
                Outputs = [.. target.Outputs.Where(output => content.Outputs.Contains(output.Key))],
                Words = new WordList([.. target.Words.Rows.Where(row => row.LearnedFrom is null ? row.Word is null || Fits(row) : row.LearnedFrom == profile.Name)]),
                Fields = target.Fields with { Gone = [] },
            }],
            // a rule for the result of another target does nothing here, and its target does not travel along
            [.. all.Rules.Where(rule => used.Contains(rule.Key) && (rule.Target is null || rule.Target == content.Target)).Select(rule => rule with { TestValues = null })],
            [profile with { Versions = [current with { Title = current.Title.Origin == VersionOrigin.Copied ? VersionTitle.First : current.Title }] }]); // the title of a copy names another supplier

        bool Fits(WordRow word) => MappingSuggester.Suggest(columns, fields, [word.Entry]).Any(one => one.Reason == SuggestionReason.Word);
    }
}
