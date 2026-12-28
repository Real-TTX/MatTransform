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

    /// <summary>What each rule for rows has done.</summary>
    public IReadOnlyList<RuleTally> Rules { get; set; } = [];

    /// <summary>What somebody should know before it goes out.</summary>
    public IReadOnlyList<CheckReason> Reasons { get; set; } = [];

    /// <summary>The first articles, for the page.</summary>
    public ResultSample Sample { get; set; } = ResultSample.None;

    /// <summary>The first rows that stay out.</summary>
    public HeldRows Held { get; set; } = HeldRows.None;

    /// <summary>What was asked for. When the same person asks for the same thing once more it is a second click.</summary>
    public RunOrder? Order { get; set; }

    /// <summary>Its files have gone out without a person.</summary>
    public bool ByItself { get; set; }

    /// <summary>Everything it was calculated with.</summary>
    public RunInput Input { get; set; } = null!;

    /// <summary>See <see cref="RunInput.Seen"/>.</summary>
    public string Seen { get; set; } = "";

    /// <summary>What the profile did by itself when the files had gone out, see <see cref="RunInput.Basis"/>: without the answers that counted for this list only. A later list that is calculated with the same needs nobody who has seen it.</summary>
    public string Basis { get; set; } = "";

    /// <summary>Articles from the whole list, to compare the next one with.</summary>
    public ArticleSample Articles { get; set; } = ArticleSample.None;

    /// <summary>Names all its articles with their prices: the same prices in another file have the same one. Empty when nothing tells the articles apart.</summary>
    public string Prices { get; set; } = "";

    /// <summary>How full each field is, where its prices lie, and whether it is another one every time.</summary>
    public IReadOnlyList<FieldLevel> Levels { get; set; } = [];

    /// <summary>The name of the supplier then. It stays when the profile is deleted.</summary>
    public string? Supplier { get; set; }

    /// <summary>Whether anything can go out.</summary>
    public bool IsBlocked => Reasons.Any(reason => reason.Blocks);
}
