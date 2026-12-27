using MatTransform.Core.Common;
using MatTransform.Core.Documents;

namespace MatTransform.Core.Profiles;

/// <summary>What is known about the lists of a supplier. What it does with them stands in its versions.</summary>
public class SupplierProfile : AuditableEntity
{
    public string Key { get; set; } = Keys.New();

    /// <summary>The supplier.</summary>
    public string Name { get; set; } = "";

    /// <summary>The name as it is compared.</summary>
    public string NameKey { get; set; } = "";
    public long TargetId { get; set; }

    /// <summary>The version that new lists are calculated with. Nothing only while the profile is being made.</summary>
    public long? CurrentVersionId { get; set; }

    /// <summary>The columns of the last list that was put out.</summary>
    public IReadOnlyList<string> KnownColumns { get; set; } = [];

    /// <summary>How the files of the supplier are called, see <see cref="SupplierFile.StemOf"/>.</summary>
    public string? FileStem { get; set; }
}

/// <summary>A profile as somebody has saved it. It is never changed: the next one gets the next number.</summary>
public class ProfileVersion
{
    public long Id { get; set; }
    public long ProfileId { get; set; }
    public int Number { get; set; }
    public ProfileContent Content { get; set; } = null!;
    public int Format { get; set; } = EngineJson.Format;

    /// <summary>What is new in it.</summary>
    public VersionTitle Title { get; set; } = VersionTitle.First;

    /// <summary>The draft it was. Whoever comes back to its page is led on from there.</summary>
    public long DraftId { get; set; }

    /// <summary>The list it was made with.</summary>
    public long? DeliveryId { get; set; }
    public long? AccountId { get; set; }

    /// <summary>The name the person had then; it stays when the account is deleted.</summary>
    public string AuthorName { get; set; } = "";
    public DateTime CreateDate { get; set; }
}
