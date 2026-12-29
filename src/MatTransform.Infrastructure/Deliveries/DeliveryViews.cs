using MatTransform.Core.Deliveries;
using MatTransform.Core.Log;
using MatTransform.Core.Profiles;
using MatTransform.Engine.Reading;

namespace MatTransform.Infrastructure.Deliveries;

/// <summary>A file that somebody sends.</summary>
/// <param name="Size">As the browser says; it is counted again.</param>
public sealed record SentFile(string Name, long Size, Func<Stream> Open);

/// <summary>A file that did not get in.</summary>
/// <param name="Reason">The key of the text.</param>
public sealed record RefusedFile(string Name, string Reason, IReadOnlyList<object?> Values);

public sealed record Arrival(IReadOnlyList<long> Added, IReadOnlyList<RefusedFile> Refused);

/// <summary>Which deliveries a list shows.</summary>
public enum DeliveryFilter
{
    All,

    /// <summary>What waits for a person.</summary>
    Open,

    /// <summary>What has gone out.</summary>
    Done,
    Unreadable,
}

/// <param name="Draft">The profile that somebody is making with it.</param>
public sealed record DeliveryLine(long Id, string FileName, DateTime At, DeliveryState State, int? Rows, int? Columns, string? Supplier = null, DraftLine? Draft = null)
{
    /// <summary>Why its result waits.</summary>
    public IReadOnlyList<CheckReason> Reasons { get; init; } = [];

    /// <summary>What is asked about its columns.</summary>
    public IReadOnlyList<ColumnQuestion> Questions { get; init; } = [];

    /// <summary>It has gone out although nobody has looked at it.</summary>
    public bool ByItself { get; init; }
}

/// <summary>What became of files that somebody has imported together.</summary>
/// <param name="ByItself">How many have gone out already although nobody has looked at them.</param>
public sealed record ArrivedFiles(int Count, int ByItself);

/// <summary>Files that have gone out.</summary>
/// <param name="Name">The supplier, or the name of the file.</param>
/// <param name="FileName">The list they were made from; nothing when that is the name already.</param>
/// <param name="Outputs">What the files are called.</param>
/// <param name="ByItself">Nobody has looked at them.</param>
public sealed record WrittenLine(long Id, string Name, string? FileName, DateTime At, int Good, IReadOnlyList<string> Outputs, bool ByItself);

/// <summary>How far a new profile is.</summary>
/// <param name="Filled">How many fields of the target have a column or a value.</param>
/// <param name="Wrong">In how many of them there is an error; nothing as long as that is not known.</param>
public sealed record DraftLine(long Id, string Supplier, int Filled, int Fields, int? Wrong = null);

/// <summary>A delivery for its page.</summary>
/// <param name="Before">The last one before it with the same content.</param>
/// <param name="Draft">The profile that somebody is making with it.</param>
public sealed record DeliveryView(long Id, string FileName, long Size, DeliveryState State, DeliveryReason? Reason, FileKind? Kind, int? Rows, int? ColumnCount, FoundList? Found, DateTime At, string PersonName,
    EarlierDelivery? Before, IReadOnlyList<HistoryLine> History, DraftLine? Draft = null)
{
    public string? Supplier { get; init; }

    /// <summary>The profile it is calculated with; nothing when that is gone.</summary>
    public long? ProfileId { get; init; }

    /// <summary>The file as it came is still there.</summary>
    public bool HasOriginal { get; init; }

    /// <summary>There is a profile that somebody could choose for it.</summary>
    public bool HasChoice { get; init; }

    /// <summary>The profile can be taken away again.</summary>
    public bool CanRelease { get; init; }

    /// <summary>What has gone out can be kept, and everything beside it goes.</summary>
    public bool CanKeep { get; init; }

    /// <summary>An answer has led to this result and can still be another one.</summary>
    public bool CanAnswerAgain { get; init; }

    /// <summary>The list that this one was compared with; nothing when there is none.</summary>
    public EarlierDelivery? Last { get; init; }

    /// <summary>The version that its answers have made of the profile when it went out.</summary>
    public int? Learned { get; init; }

    /// <summary>What another calculation would change; nothing when it would give the same.</summary>
    public ChangedSince? Changed { get; init; }
}

/// <summary>A delivery nobody has a profile for yet, and what a new one would begin with.</summary>
/// <param name="Supplier">Proposed after the name of the file.</param>
public sealed record ProfileChoice(long Id, string FileName, FileKind Kind, int Rows, int Columns, string Supplier, IReadOnlyList<TargetChoice> Targets, IReadOnlyList<ProfileMatch> Profiles)
{
    /// <summary>What else is in the file; nothing when everything is read.</summary>
    public OtherLists? Others { get; init; }

    /// <summary>It belongs to a supplier already, and somebody looks for another one.</summary>
    public bool HasProfile { get; init; }

    /// <summary>The profiles that know most of the columns, when they know more than half of their own. Of several that are just as good the name of the file decides.</summary>
    public IReadOnlyList<ProfileMatch> Likely
    {
        get
        {
            var best = Profiles.Where(one => one.Share > 0.5m && one.Share == Profiles[0].Share).ToList();
            return best.Count(one => one.IsNamed) == 1 ? [best.Find(one => one.IsNamed)!] : best;
        }
    }

    /// <summary>The one it is most likely; nothing when nobody can tell.</summary>
    public ProfileMatch? Best => Likely is [var only] ? only : null;
}

/// <summary>A profile that somebody can choose for a list.</summary>
/// <param name="There">How many of its columns are in the list.</param>
/// <param name="All">How many it knows.</param>
/// <param name="IsNamed">The file is called like the ones of this supplier.</param>
public sealed record ProfileMatch(long Id, string Name, int There, int All, bool IsNamed = false)
{
    public decimal Share => All == 0 ? 0 : (decimal)There / All;
}

public sealed record TargetChoice(string Key, string Name);

public sealed record EarlierDelivery(long Id, DateTime At);

/// <param name="Who">Nobody means MatTransform itself.</param>
public sealed record HistoryLine(DateTime At, Severity Level, string Text, string? Who);
