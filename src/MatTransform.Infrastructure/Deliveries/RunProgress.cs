using System.Collections.Concurrent;
using MatTransform.Core.Deliveries;

namespace MatTransform.Infrastructure.Deliveries;

/// <summary>How far a calculation is.</summary>
/// <param name="File">Which file is being written, counted from 1.</param>
/// <param name="Done">Rows of the list that are done, for this file.</param>
public sealed record RunState(RunMode Mode, int File, int Files, int Done, int Rows)
{
    public int Percent => Rows == 0 ? 0 : (int)(100L * ((((long)File - 1) * Rows) + Done) / ((long)Files * Rows));
}

/// <summary>Tells the page of a delivery how far its calculation is. Only the program that calculates knows it, and it is no loss when nobody does.</summary>
public sealed class RunProgress
{
    private readonly ConcurrentDictionary<long, RunState> _states = new();

    public RunState? Of(long delivery) => _states.GetValueOrDefault(delivery);

    internal void Set(long delivery, RunState state) => _states[delivery] = state;

    internal void End(long delivery) => _states.TryRemove(delivery, out _);
}
