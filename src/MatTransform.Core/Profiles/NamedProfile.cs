using MatTransform.Core.Documents;

namespace MatTransform.Core.Profiles;

/// <summary>A profile as it is used at this moment, or as somebody is changing it.</summary>
/// <param name="Name">The supplier.</param>
public sealed record NamedProfile(string Name, ProfileContent Content);
