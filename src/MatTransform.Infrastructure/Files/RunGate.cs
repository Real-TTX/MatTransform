namespace MatTransform.Infrastructure.Files;

/// <summary>Who wants to read a file.</summary>
internal enum GatePlace
{
    /// <summary>The jobs of the deliveries.</summary>
    Jobs,

    /// <summary>Somebody who waits for it on a page.</summary>
    Person,
}

/// <summary>
/// One place for the jobs and one for whoever sits in front of a page: ten uploads never keep a person waiting, and nobody stops the deliveries. A heavy file takes both, so that nothing
/// else needs memory beside it.
/// </summary>
public sealed class RunGate : IDisposable
{
    private readonly SemaphoreSlim _jobs = new(1);
    private readonly SemaphoreSlim _person = new(1);

    /// <returns>Leaves the place when it is disposed.</returns>
    internal async Task<IDisposable> EnterAsync(GatePlace place, bool heavy, CancellationToken cancel)
    {
        SemaphoreSlim[] places = heavy ? [_jobs, _person] : place == GatePlace.Jobs ? [_jobs] : [_person]; // always in this order, otherwise two heavy ones wait for each other
        var taken = new Pass();
        try
        {
            foreach (var one in places)
            {
                await one.WaitAsync(cancel);
                taken.Add(one);
            }

            return taken;
        }
        catch
        {
            taken.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        _jobs.Dispose();
        _person.Dispose();
    }

    private sealed class Pass : IDisposable
    {
        private readonly Stack<SemaphoreSlim> _places = [];

        public void Add(SemaphoreSlim place) => _places.Push(place);

        public void Dispose()
        {
            while (_places.TryPop(out var place))
            {
                place.Release();
            }
        }
    }
}
