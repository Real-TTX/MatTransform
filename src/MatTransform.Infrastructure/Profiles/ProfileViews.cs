using MatTransform.Core.Bench;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Core.Targets;
using MatTransform.Infrastructure.Deliveries;

namespace MatTransform.Infrastructure.Profiles;

/// <param name="Version">The version that holds.</param>
/// <param name="LastAt">When something has gone out with it last.</param>
/// <param name="LastGood">How many articles that were.</param>
/// <param name="Open">The newest list that waits for somebody.</param>
public sealed record ProfileLine(long Id, string Name, string Target, int Version, DateTime? LastAt, int? LastGood, OpenList? Open);

public sealed record OpenList(long Id, DeliveryState State);

/// <param name="AuthorName">The name the person had then.</param>
public sealed record VersionLine(int Number, VersionTitle Title, string AuthorName, DateTime At);

/// <summary>What somebody has changed at a profile and not saved yet.</summary>
public sealed record OwnChanges(long Draft, int Revision, int Count);

/// <summary>What is needed to say in words what a version does.</summary>
/// <param name="Fields">Those of its target; empty when that is gone.</param>
/// <param name="Rules">What the saved rules are called, by their key.</param>
/// <param name="Outputs">What the outputs are called, by their key.</param>
/// <param name="Target">Nothing when it is gone.</param>
public sealed record VersionWords(FieldList Fields, IReadOnlyDictionary<string, RuleName> Rules, IReadOnlyDictionary<string, string> Outputs, string? Target);

/// <summary>A profile for its page.</summary>
/// <param name="Newest">The newest versions, that one first which holds.</param>
/// <param name="Open">The lists that wait for somebody, as many as the page shows.</param>
/// <param name="Changes">Those of the person who looks; nothing when there are none.</param>
/// <param name="HasList">There is a list to open the workbench with.</param>
/// <param name="Seen">What the form with the name has to carry along.</param>
public sealed record ProfileView(long Id, string Name, string? Description, int Version, ProfileContent Content, VersionWords Words, IReadOnlyList<VersionLine> Newest, int Versions,
    IReadOnlyList<DeliveryLine> Open, int OpenCount, OwnChanges? Changes, bool HasList, string Seen)
{
    /// <summary>The fields that hold the name of the supplier. They change with it.</summary>
    public IReadOnlyList<string> Named { get; init; } = [];

    /// <summary>Every list waits, because nothing tells its articles apart.</summary>
    public bool CannotCompare { get; init; }
}

/// <summary>One version beside another one.</summary>
/// <param name="Current">The number of the version that holds.</param>
/// <param name="Numbers">All versions, the newest first.</param>
public sealed record VersionPair(long Profile, string Name, VersionSide Before, VersionSide After, int Current, IReadOnlyList<int> Numbers)
{
    public IReadOnlyList<VersionChange> Changes => VersionDiff.Between(Before.Content, After.Content);
}

/// <summary>What somebody has changed and not saved yet, beside the version that holds.</summary>
/// <param name="Name">The supplier.</param>
public sealed record DraftPair(long Draft, string Name, VersionSide Saved, ProfileContent Mine, VersionWords Words)
{
    public IReadOnlyList<VersionChange> Changes => VersionDiff.Between(Saved.Content, Mine);
}

/// <param name="IsUsable">Its target is still there.</param>
public sealed record VersionSide(VersionLine Line, ProfileContent Content, VersionWords Words)
{
    public bool IsUsable => Words.Target is not null;
}
