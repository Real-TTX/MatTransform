using MatTransform.Engine.Reading;

namespace MatTransform.Core.Deliveries;

/// <summary>A file that has arrived, and what became of it.</summary>
public class Delivery
{
    public long Id { get; set; }

    /// <summary>The name of the file for reading. On the disk it lies under the number.</summary>
    public string FileName { get; set; } = "";
    public long Size { get; set; }

    /// <summary>The same content has the same one.</summary>
    public string Sha256 { get; set; } = "";
    public DeliveryState State { get; set; }

    /// <summary>Why the file cannot be read, or why the files could not be written.</summary>
    public DeliveryReason? Reason { get; set; }

    /// <summary>What the file is. Nothing until it was read once.</summary>
    public FileKind? Kind { get; set; }
    public int? Rows { get; set; }

    /// <summary>All columns, also when only the first of them are kept in <see cref="Found"/>.</summary>
    public int? ColumnCount { get; set; }

    /// <summary>What was found when nobody had said yet how to read the file.</summary>
    public FoundList? Found { get; set; }

    /// <summary>The name of the supplier. It stays when the profile is deleted.</summary>
    public string? Supplier { get; set; }
    public long? ProfileId { get; set; }

    /// <summary>The newest calculation.</summary>
    public long? RunId { get; set; }

    /// <summary>The one whose files can be downloaded.</summary>
    public long? WrittenRunId { get; set; }
    public DateTime CreateDate { get; set; }
    public long? AccountId { get; set; }

    /// <summary>The name the person had then; it stays when the account is deleted.</summary>
    public string PersonName { get; set; } = "";
    public uint Version { get; set; }
}

/// <summary>Where a delivery stands. The numbers are stored.</summary>
public enum DeliveryState
{
    /// <summary>The file has arrived and is being looked at.</summary>
    Reading = 0,

    /// <summary>The file is no list, or too large for one.</summary>
    Unreadable = 1,

    /// <summary>Rows and columns are known, and somebody has to say what they are good for.</summary>
    Choosing = 2,

    /// <summary>Something went wrong that has nothing to do with the file.</summary>
    Failed = 3,

    /// <summary>Somebody is making a profile for a new supplier with it.</summary>
    Drafting = 4,

    /// <summary>All rows are being calculated with the profile of the supplier, or the files are being written.</summary>
    Calculating = 5,

    /// <summary>The result is there, and somebody has to look at it before it goes out.</summary>
    Check = 6,

    /// <summary>The files are written.</summary>
    Done = 7,
}

public static class DeliveryStates
{
    /// <summary>The states in which a delivery waits for a person.</summary>
    public static readonly DeliveryState[] Waiting = [DeliveryState.Choosing, DeliveryState.Failed, DeliveryState.Drafting, DeliveryState.Check];

    /// <summary>The states in which MatTransform works on a delivery, and nobody else can do anything with it.</summary>
    public static readonly DeliveryState[] Busy = [DeliveryState.Reading, DeliveryState.Calculating];

    /// <summary>The states in which a delivery has a profile and can be calculated anew.</summary>
    public static readonly DeliveryState[] Calculable = [DeliveryState.Check, DeliveryState.Done, DeliveryState.Failed];
}
