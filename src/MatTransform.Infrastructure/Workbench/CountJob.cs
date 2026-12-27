using MatTransform.Core.Bench;
using MatTransform.Core.Deliveries;
using MatTransform.Infrastructure.Files;

namespace MatTransform.Infrastructure.Workbench;

/// <summary>One pass over all rows of a file with one profile.</summary>
internal sealed class CountJob(string key, KnownFile file, RunInput input)
{
    private readonly TaskCompletionSource<int> _opened = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<Tally> _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _rows;

    public string Key { get; } = key;

    public KnownFile File { get; } = file;

    public RunInput Input { get; } = input;

    public CancellationTokenSource Stop { get; } = new();

    /// <summary>Somebody has changed the profile, and nobody wants these numbers any more.</summary>
    public bool IsStopped => Stop.IsCancellationRequested;

    /// <summary>The number of rows, as soon as the file is open.</summary>
    public Task<int> Opened => _opened.Task;

    public Task<Tally> Done => _done.Task;

    /// <summary>Rows that were looked at so far. Some rules need the whole file to go by before the first row is done, and that is a part of the work.</summary>
    public int Rows => Volatile.Read(ref _rows) / Input.Rounds();

    public Tally? Result => Done.IsCompletedSuccessfully ? Done.Result : null;

    /// <summary>Trying the same once more would end the same way.</summary>
    public bool IsLasting => !Done.IsFaulted || CountFailure.Of(Done.Exception!.InnerException!) is not null;

    public void Open(int rows) => _opened.TrySetResult(rows);

    public void Count() => Interlocked.Increment(ref _rows);

    public void End(Tally tally) => _done.TrySetResult(tally);

    public void Fail(Exception error)
    {
        if (_opened.TrySetException(error))
        {
            _ = _opened.Task.Exception; // whoever waits for it has seen it, and nobody has to
        }

        if (_done.TrySetException(error))
        {
            _ = _done.Task.Exception;
        }
    }

    /// <summary>Why the task has ended badly. Being stopped is no reason.</summary>
    public Exception? ErrorOf(Task task) => task.IsFaulted && !IsStopped ? task.Exception.InnerException : null;
}
