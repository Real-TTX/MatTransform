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
/// <param name="Version">The version of the profile that the person knows of. When it is another one by now the page says so.</param>
/// <param name="Run">The result that the person has looked at.</param>
/// <param name="ByItself">The files may go out without a person when nothing speaks against it, see <see cref="RunJudge.MayGo"/>. Whatever somebody has calculated by hand waits.</param>
public sealed record RunOrder(RunMode Mode, IReadOnlyList<string> Outputs, string Language, string? Seen = null, long? Account = null, int? Version = null, long? Run = null, bool ByItself = false)
{
    /// <summary>Why a person has asked for it; nothing when the reasons say it anyway.</summary>
    public CheckCode? Because { get; init; }

    public static RunOrder Judge(string language, int? version = null) => new(RunMode.Judge, [], language, Version: version);

    /// <summary>A person has said whose list it is, because MatTransform was not sure. So somebody has to see what comes of it.</summary>
    public static RunOrder ByHand(string language) => Judge(language) with { Because = CheckCode.ChosenByHand };

    /// <summary>The first calculation of a list that was recognised, or the one after an answer.</summary>
    /// <param name="account">Who has answered; nobody when MatTransform has recognised it.</param>
    public static RunOrder Go(string language, long? account = null) => new(RunMode.Judge, [], language, Account: account, ByItself: true);

    public static RunOrder Write(Person actor, IReadOnlyList<string> outputs, string seen, int version, long? run = null)
    {
        ArgumentNullException.ThrowIfNull(actor);
        return new(RunMode.Write, outputs, actor.Language, seen, actor.Id, version, run);
    }

    /// <summary>The same person wants the same files of the same result.</summary>
    public bool IsSameAs(RunOrder other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Mode == other.Mode && Run is not null && Run == other.Run && Account == other.Account && Outputs.Order(StringComparer.Ordinal).SequenceEqual(other.Outputs.Order(StringComparer.Ordinal));
    }
}
