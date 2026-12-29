using MatTransform.Core.Documents;

namespace MatTransform.Infrastructure.Workbench;

/// <summary>How a draft was before its last change, so that whoever has made it can take it back. After a restart nobody can, and the page says so.</summary>
public sealed class ChangeMemory
{
    private const int Most = 200;

    private readonly Lock _lock = new();
    private readonly Dictionary<long, Change> _last = [];
    private long _clock;

    /// <param name="revision">The one that the change has made.</param>
    internal void Keep(long draft, long person, int revision, ProfileContent before)
    {
        lock (_lock)
        {
            _last[draft] = new Change(person, revision, before, _clock++);
            if (_last.Count > Most)
            {
                _last.Remove(_last.MinBy(one => one.Value.Used).Key);
            }
        }
    }

    /// <returns>Nothing when that was not the last change, or somebody else has made it.</returns>
    internal ProfileContent? Before(long draft, long person, int revision)
    {
        lock (_lock)
        {
            return _last.TryGetValue(draft, out var change) && (change.Person, change.Revision) == (person, revision) ? change.Before : null;
        }
    }

    private sealed record Change(long Person, int Revision, ProfileContent Before, long Used);
}
