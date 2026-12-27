using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Engine.Writing;

namespace MatTransform.Core.Backup;

/// <summary>What a file holds. The names are written into it.</summary>
public enum BackupKind
{
    /// <summary>Everything that people have set up.</summary>
    Backup,

    /// <summary>One profile and what it needs.</summary>
    Profile,
}

/// <summary>
/// What people have set up, apart from the installation itself: neither people nor passwords, neither the mail server nor the address, and no deliveries. All of it goes by its key, which is the
/// same on every installation. The state of the installation has the same form, so that both can be compared.
/// </summary>
/// <param name="Created">When it was made, in UTC.</param>
/// <param name="Settings">Nothing in the file of one profile.</param>
public sealed record BackupContent(BackupKind Kind, DateTime Created, IReadOnlyList<BackupTarget> Targets, IReadOnlyList<BackupRule> Rules, IReadOnlyList<BackupProfile> Profiles, BackupSettings? Settings = null);

public sealed record BackupTarget(string Key, string Name, string TechnicalName, FieldList Fields, WordList Words, IReadOnlyList<BackupOutput> Outputs, string? Description = null);

public sealed record BackupOutput(string Key, string Name, Output Content, string? Description = null);

/// <param name="Target">The key of the target whose fields the rule speaks of, for <see cref="RuleStage.Result"/>.</param>
/// <param name="TestValues">Not in the file of one profile: they may come from the lists of others.</param>
public sealed record BackupRule(string Key, string Name, RuleStage Stage, RuleContent Content, string? Target = null, string? Description = null, string? TestValues = null);

/// <param name="Versions">The newest ones, the current one last.</param>
/// <param name="KnownColumns">By these a profile that is new here recognises the next list. One that is here goes on knowing what it knows.</param>
public sealed record BackupProfile(string Key, string Name, IReadOnlyList<BackupVersion> Versions, IReadOnlyList<string> KnownColumns, string? FileStem = null, string? Description = null)
{
    /// <summary>What new lists are calculated with.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ProfileContent Content => Versions[^1].Content;
}

/// <summary>A version without the person who has made it.</summary>
public sealed record BackupVersion(int Number, ProfileContent Content, VersionTitle Title, DateTime Date);

/// <param name="KeepDeliveries">See <see cref="Settings.Setting.KeepDeliveries"/>.</param>
public sealed record BackupSettings(int KeepDeliveries);
