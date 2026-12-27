using MatTransform.Engine.Mapping;

namespace MatTransform.Core.Documents;

/// <summary>What a supplier needs: how the list is read and mapped, and what comes out of it.</summary>
/// <param name="Target">The key of the target.</param>
/// <param name="Outputs">The keys of the files that are made.</param>
/// <param name="AlwaysAsk">Nothing goes out before somebody has looked at it.</param>
public sealed record ProfileContent(Profile Profile, string Target, IReadOnlyList<string> Outputs, bool AlwaysAsk = false);
