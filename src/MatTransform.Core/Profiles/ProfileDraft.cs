using MatTransform.Core.Common;
using MatTransform.Core.Documents;

namespace MatTransform.Core.Profiles;

/// <summary>A profile that somebody is still working on. Every change is stored at once, so there is nothing to lose.</summary>
public class ProfileDraft : AuditableEntity
{
    /// <summary>The list it is made with. A draft for a supplier with a profile outlives it.</summary>
    public long? DeliveryId { get; set; }

    /// <summary>The profile that is being changed; nothing for a new supplier.</summary>
    public long? ProfileId { get; set; }

    /// <summary>The version it began with. When the profile has another one by now, somebody else has saved.</summary>
    public long? BaseVersionId { get; set; }

    /// <summary>Who has begun it. One for a new supplier belongs to everybody who may change profiles, one for a known supplier to this person.</summary>
    public long? AccountId { get; set; }

    /// <summary>The supplier.</summary>
    public string Name { get; set; } = "";

    /// <summary>The name as it is compared: every supplier has one profile.</summary>
    public string NameKey { get; set; } = "";
    public ProfileContent Content { get; set; } = null!;
    public int Format { get; set; } = EngineJson.Format;

    /// <summary>One more with every change. Whoever changes something says which one they have seen.</summary>
    public int Revision { get; set; } = 1;

    /// <summary>In how many fields there was an error when all rows were counted last. Nothing after a change, until they are counted again.</summary>
    public int? Wrong { get; set; }

    /// <summary>When that was. What has changed since at the target or at a rule is not in the number.</summary>
    public DateTime? CountedAt { get; set; }
}
