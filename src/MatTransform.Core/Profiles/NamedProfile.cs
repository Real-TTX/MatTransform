using MatTransform.Core.Documents;

namespace MatTransform.Core.Profiles;

/// <summary>A profile as it is used at this moment, or as somebody is changing it.</summary>
/// <param name="Name">The supplier.</param>
/// <param name="Profile">The number of the saved profile; nothing for changes that are not saved yet.</param>
/// <param name="Draft">The number of these changes.</param>
public sealed record NamedProfile(string Name, ProfileContent Content, long? Profile = null, long? Draft = null);
