using MatTransform.Core.Common;
using MatTransform.Core.Documents;

namespace MatTransform.Core.Profiles;

/// <summary>A profile that somebody is still working on. Every change is stored at once, so there is nothing to lose.</summary>
public class ProfileDraft : AuditableEntity
{
    /// <summary>The list it is made with.</summary>
    public long? DeliveryId { get; set; }

    /// <summary>Who has begun it. It belongs to everybody who may change profiles.</summary>
    public long? AccountId { get; set; }

    /// <summary>The supplier.</summary>
    public string Name { get; set; } = "";
    public ProfileContent Content { get; set; } = null!;
    public int Format { get; set; } = EngineJson.Format;

    /// <summary>One more with every change. Whoever changes something says which one they have seen.</summary>
    public int Revision { get; set; } = 1;
}
