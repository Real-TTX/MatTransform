namespace MatTransform.Infrastructure.Accounts;

/// <summary>Whose changes are written into <c>CreateUserId</c> and <c>UpdateUserId</c>. The session sets it; without one it is the program itself.</summary>
public sealed class CurrentAccount
{
    public long? Id { get; internal set; }
}
