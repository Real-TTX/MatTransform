using MatTransform.Core.Deliveries;
using MatTransform.Core.Log;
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
    Unreadable,
}

/// <param name="Draft">The profile that somebody is making with it.</param>
public sealed record DeliveryLine(long Id, string FileName, DateTime At, DeliveryState State, int? Rows, int? Columns, DraftLine? Draft = null);

/// <summary>How far a new profile is.</summary>
/// <param name="Filled">How many fields of the target have a column or a value.</param>
/// <param name="Wrong">In how many of them there is an error; nothing as long as that is not known.</param>
public sealed record DraftLine(long Id, string Supplier, int Filled, int Fields, int? Wrong = null);

/// <summary>A delivery for its page.</summary>
/// <param name="Before">The last one before it with the same content.</param>
/// <param name="Draft">The profile that somebody is making with it.</param>
public sealed record DeliveryView(long Id, string FileName, long Size, DeliveryState State, DeliveryReason? Reason, FileKind? Kind, int? Rows, int? ColumnCount, FoundList? Found, DateTime At, string PersonName,
    EarlierDelivery? Before, IReadOnlyList<HistoryLine> History, DraftLine? Draft = null);

/// <summary>A delivery nobody has a profile for yet, and what a new one would begin with.</summary>
/// <param name="Supplier">Proposed after the name of the file.</param>
public sealed record ProfileChoice(long Id, string FileName, FileKind Kind, int Rows, int Columns, string Supplier, IReadOnlyList<TargetChoice> Targets);

public sealed record TargetChoice(string Key, string Name);

public sealed record EarlierDelivery(long Id, DateTime At);

/// <param name="Who">Nobody means MatTransform itself.</param>
public sealed record HistoryLine(DateTime At, Severity Level, string Text, string? Who);
