using MatTransform.Engine.Mapping;

namespace MatTransform.Core.Documents;

/// <summary>What a supplier needs: how the list is read and mapped, and what comes out of it.</summary>
/// <param name="Target">The key of the target.</param>
/// <param name="Outputs">The keys of the files that are made.</param>
/// <param name="AlwaysAsk">Nothing goes out before somebody has looked at it.</param>
public sealed record ProfileContent(Profile Profile, string Target, IReadOnlyList<string> Outputs, bool AlwaysAsk = false)
{
    /// <summary>The fields that a person has changed. All others hold what was proposed for them, and another way to read the file may propose something else.</summary>
    public IReadOnlyList<string> Touched { get; init; } = [];

    /// <summary>All sheets or lists of the file when somebody said that the right one is read. When a later file has more of them, the person hears of it.</summary>
    public IReadOnlyList<string> KnownLists { get; init; } = [];
}
