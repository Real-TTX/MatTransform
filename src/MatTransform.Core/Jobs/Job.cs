namespace MatTransform.Core.Jobs;

/// <summary>Where a job stands. The numbers are stored. A job that is done has no row any more.</summary>
public enum JobState
{
    Waiting = 0,
    Running = 1,
    Failed = 2,
}

/// <summary>Work that is done after the request, also after a restart. It is written down together with the change that needs it.</summary>
public class Job
{
    public long Id { get; set; }
    public string Kind { get; set; } = string.Empty;

    /// <summary>Jobs of one lane are done one after the other, those of different lanes side by side.</summary>
    public string Lane { get; set; } = string.Empty;

    /// <summary>What the job is about. Of the same kind and subject only one is waiting.</summary>
    public long? Subject { get; set; }
    public string? Payload { get; set; }
    public JobState State { get; set; }
    public DateTime RunAt { get; set; }

    /// <summary>The process that runs it has it until then. A process that has died does not come back for it, so another one takes it over.</summary>
    public DateTime? LockedUntil { get; set; }

    /// <summary>The number of the try. It is also the receipt: only whoever has the current number writes down how it went.</summary>
    public int Attempt { get; set; }

    /// <summary>How often the process has died under it.</summary>
    public int Lost { get; set; }
    public string? Error { get; set; }
    public DateTime CreateDate { get; set; }
}
