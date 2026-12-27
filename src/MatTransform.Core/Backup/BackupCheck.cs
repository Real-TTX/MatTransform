using System.Text.RegularExpressions;
using MatTransform.Core.Common;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Core.Settings;

namespace MatTransform.Core.Backup;

/// <summary>Whether what stands in a backup could have been set up here. Its fingerprint may be right all the same: somebody may have written the file by hand.</summary>
internal static partial class BackupCheck
{
    /// <returns>The same with every profile in order.</returns>
    /// <exception cref="RuleException">Something is not as it should be. It does not say what: nobody can do anything about it.</exception>
    public static BackupContent Demand(BackupContent content)
    {
        Require(content.Created.Kind == DateTimeKind.Utc && Enum.IsDefined(content.Kind) && (content.Settings is null || Setting.KeepChoices.Contains(content.Settings.KeepDeliveries)));
        DemandKeys(content.Targets.Select(target => (target.Key, target.Name)));
        DemandKeys(content.Rules.Select(rule => (rule.Key, rule.Name)));
        DemandKeys(content.Profiles.Select(profile => (profile.Key, profile.Name)));
        DemandDistinct(content.Targets.SelectMany(target => target.Outputs).Select(output => output.Key));
        var targets = content.Targets.Select(target => target.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var target in content.Targets)
        {
            Demand(target);
        }

        foreach (var rule in content.Rules)
        {
            Require(Enum.IsDefined(rule.Stage) && rule.Stage == RuleStage.Result == rule.Target is not null && (rule.Target is null || targets.Contains(rule.Target)));
            DemandText(rule.Description, Limits.Description);
            DemandText(rule.TestValues, Limits.TestValues);
            RuleCheck.Demand(rule.Content, rule.Stage, Languages.German);
        }

        return content with { Profiles = [.. content.Profiles.Select(profile => InOrder(profile, targets))] };
    }

    private static void Demand(BackupTarget target)
    {
        DemandText(target.TechnicalName, Limits.Name);
        DemandText(target.Description, Limits.Description);
        var fields = target.Fields.Rows.Select(row => row.Field).ToList();
        Require(fields.Count <= Limits.FieldsOfATarget && target.Fields.Gone.Count <= Limits.FieldsOfATarget && target.Fields.Rows.All(row => Enum.IsDefined(row.Group) && Enum.IsDefined(row.Field.Type)));
        DemandKeys(fields.Select(field => (field.Id, field.Name)));
        DemandDistinct(fields.Select(field => NameKey.Of(field.TechnicalName)));
        fields.ForEach(field => DemandName(field.TechnicalName));
        foreach (var row in target.Fields.Rows)
        {
            DemandText(row.Description, Limits.Description);
        }

        foreach (var gone in target.Fields.Gone)
        {
            Require(IsKey(gone.Id));
            DemandText(gone.Name, Limits.Name);
        }

        var words = target.Words.Rows;
        Require(words.Count <= Limits.WordsOfATarget && words.All(row => IsKey(row.Key) && (row.Word is null) == (row.Key == WordList.SameName)));
        DemandDistinct(words.Select(row => row.Key));
        DemandDistinct(words.Where(row => row.Word is not null).Select(row => NameKey.Of(row.Word!.Word)));
        foreach (var row in words)
        {
            Require(row.Word is null || (row.Word.Word.Trim().Length > 0 && IsKey(row.Word.FieldId)));
            DemandText(row.Word?.Word, Limits.Word);
            DemandText(row.LearnedFrom, Limits.Name);
        }

        Typed.Demand(target.Fields);
        Typed.Demand(target.Words);
        Require(target.Outputs.Count <= Limits.OutputsOfATarget);
        DemandKeys(target.Outputs.Select(output => (output.Key, output.Name)));
        foreach (var output in target.Outputs)
        {
            Require(output.Content.Fields.Count <= Limits.FieldsOfATarget && output.Content.Fields.All(IsKey));
            DemandText(output.Description, Limits.Description);
            DemandText(output.Content.FileName, Limits.Name);
            Typed.Demand(output.Content);
        }
    }

    private static BackupProfile InOrder(BackupProfile profile, HashSet<string> targets)
    {
        Require(profile.Versions.Count is > 0 and <= Limits.VersionsInABackup && profile.KnownColumns.Count <= Limits.Columns);
        DemandText(profile.Description, Limits.Description);
        DemandText(profile.FileStem, Limits.Word);
        foreach (var column in profile.KnownColumns)
        {
            DemandText(column, Limits.ColumnName);
        }

        var number = 0;
        foreach (var version in profile.Versions)
        {
            Require(version.Number > number && version.Date.Kind == DateTimeKind.Utc);
            number = version.Number;
            _ = version.Title.Text(Languages.German); // a title that lacks its names breaks here and not on the page
        }

        Require(targets.Contains(profile.Content.Target));
        return profile with { Versions = [.. profile.Versions.Select(version => version with { Content = ProfileCheck.Normalise(version.Content) })] };
    }

    private static void DemandKeys(IEnumerable<(string Key, string Name)> parts)
    {
        var all = parts.ToList();
        Require(all.TrueForAll(part => IsKey(part.Key)));
        DemandDistinct(all.Select(part => part.Key));
        DemandDistinct(all.Select(part => NameKey.Of(part.Name)));
        all.ForEach(part => DemandName(part.Name));
    }

    private static void DemandDistinct(IEnumerable<string> all)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        Require(all.All(seen.Add));
    }

    /// <summary>The names here have no blanks at their ends, so one that has some would be another one than it looks like.</summary>
    private static void DemandName(string name) => Require(Typed.Name(name) == name);

    private static void DemandText(string? text, int most) => Require(text is null || (text.Length <= most && CleanText.Of(text) == text));

    private static bool IsKey(string key) => KeyPattern().IsMatch(key);

    private static void Require(bool isRight)
    {
        if (!isRight)
        {
            throw new RuleException("Rule.BackupDamaged");
        }
    }

    [GeneratedRegex(@"\A[a-z0-9_-]{1,20}\z", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();
}
