using MatTransform.Core.Rights;

namespace MatTransform.Core.Accounts;

/// <summary>Who is asking. Every service method takes one and checks its rights itself.</summary>
public sealed record Person(long Id, string Name, string Email, string Language, string? Theme, AppRole Role)
{
    public bool Can(Right right) => Role.Has(right);

    /// <exception cref="ForbiddenException">The role does not allow it.</exception>
    public void Demand(Right right)
    {
        if (!Can(right))
        {
            throw new ForbiddenException();
        }
    }
}

/// <summary>From where a request comes, for the list of signed-in devices.</summary>
public sealed record ClientInfo(string? IpAddress, string? UserAgent);

/// <summary>The open session of a request.</summary>
public sealed record Session(long Id, bool Persistent, Person Person);
