namespace MatTransform.Core.Log;

/// <summary>What of the log is shown.</summary>
public enum LogFilter
{
    All,

    /// <summary>Warnings and errors.</summary>
    Problems,

    /// <summary>What people have done, not MatTransform by itself.</summary>
    People,
}
