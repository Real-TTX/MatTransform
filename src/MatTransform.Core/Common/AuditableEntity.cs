namespace MatTransform.Core.Common;

/// <summary>A row that says when it was made and changed and by whom. The database layer fills this in; the user 0 is the program itself.</summary>
public abstract class AuditableEntity
{
    public long Id { get; set; }
    public DateTime CreateDate { get; set; }
    public long CreateUserId { get; set; }
    public DateTime UpdateDate { get; set; }
    public long UpdateUserId { get; set; }
}
