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

public sealed record DeliveryLine(long Id, string FileName, DateTime At, DeliveryState State, int? Rows, int? Columns);

/// <summary>A delivery for its page.</summary>
/// <param name="Before">The last one before it with the same content.</param>
public sealed record DeliveryView(long Id, string FileName, long Size, DeliveryState State, DeliveryReason? Reason, FileKind? Kind, int? Rows, int? ColumnCount, FoundList? Found, DateTime At, string PersonName,
    EarlierDelivery? Before, IReadOnlyList<HistoryLine> History);

public sealed record EarlierDelivery(long Id, DateTime At);

/// <param name="Who">Nobody means MatTransform itself.</param>
public sealed record HistoryLine(DateTime At, Severity Level, string Text, string? Who);
