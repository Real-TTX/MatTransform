using MatTransform.Core.Bench;

namespace MatTransform.Core.Deliveries;

/// <summary>What came out when all rows of a delivery were calculated. It is never changed. Of each delivery the newest one stays, and the one whose files were written last.</summary>
public class DeliveryRun
{
    public long Id { get; set; }
    public long DeliveryId { get; set; }
    public long? VersionId { get; set; }
    public int VersionNumber { get; set; }

    /// <summary>The program that has calculated it.</summary>
    public string AppVersion { get; set; } = "";
    public DateTime StartedAt { get; set; }
    public DateTime EndedAt { get; set; }

    /// <summary>All rows of the list: those that go out, those with an error and those that a rule leaves out.</summary>
    public int Read { get; set; }
    public int Good { get; set; }
    public int HeldBack { get; set; }
    public int Dropped { get; set; }
    public IReadOnlyList<CountedFinding> Findings { get; set; } = [];

    /// <summary>What somebody should know before it goes out.</summary>
    public IReadOnlyList<CheckReason> Reasons { get; set; } = [];

    /// <summary>The first articles.</summary>
    public ResultSample Sample { get; set; } = ResultSample.None;

    /// <summary>Everything it was calculated with.</summary>
    public RunInput Input { get; set; } = null!;

    /// <summary>See <see cref="RunInput.Seen"/>.</summary>
    public string Seen { get; set; } = "";

    /// <summary>Whether anything can go out.</summary>
    public bool IsBlocked => Reasons.Any(reason => reason.Blocks);
}
