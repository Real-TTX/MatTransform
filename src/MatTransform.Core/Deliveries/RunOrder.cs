using MatTransform.Core.Accounts;

namespace MatTransform.Core.Deliveries;

/// <summary>What is to be done with a delivery.</summary>
public enum RunMode
{
    /// <summary>Calculate it and see whether it can go out.</summary>
    Judge,

    /// <summary>Calculate it and write the files.</summary>
    Write,
}

/// <summary>What a job is told that calculates a delivery.</summary>
/// <param name="Outputs">The keys of the files that are to be written.</param>
/// <param name="Seen">The fingerprint of what the person has looked at. When it is another one by now nothing is written.</param>
/// <param name="Account">Who wants the files.</param>
/// <param name="Language">In what language the file with the rows that stay out explains itself.</param>
public sealed record RunOrder(RunMode Mode, IReadOnlyList<string> Outputs, string Language, string? Seen = null, long? Account = null)
{
    public static RunOrder Judge() => new(RunMode.Judge, [], Languages.German);

    public static RunOrder Write(Person actor, IReadOnlyList<string> outputs, string seen)
    {
        ArgumentNullException.ThrowIfNull(actor);
        return new(RunMode.Write, outputs, actor.Language, seen, actor.Id);
    }
}
