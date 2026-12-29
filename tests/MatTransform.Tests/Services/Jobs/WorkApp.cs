using System.Collections.Concurrent;
using MatTransform.Core.Jobs;
using MatTransform.Infrastructure.Jobs;
using MatTransform.Tests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Jobs;

/// <summary>An app with a kind of job that does what the test wants.</summary>
public sealed class WorkApp(TestDatabases databases) : TestApp(databases)
{
    internal TestWork Work { get; } = new();

    protected override void Extend(IWebHostBuilder host) => host.ConfigureTestServices(services => services.AddSingleton<IJobHandler>(Work));
}

internal sealed class TestWork : IJobHandler
{
    public const string Name = "test";

    private readonly ConcurrentQueue<long?> _subjects = new();

    public string Kind => Name;

    public string Lane => Name;

    public Func<Job, CancellationToken, Task> Do { get; set; } = null!;

    public TimeSpan? Pause { get; set; }

    public IEnumerable<long?> Subjects => _subjects;

    public int Runs => _subjects.Count;

    public void Reset()
    {
        (Do, Pause) = ((_, _) => Task.CompletedTask, null);
        _subjects.Clear();
    }

    public Task RunAsync(Job job, CancellationToken cancel)
    {
        _subjects.Enqueue(job.Subject);
        return Do(job, cancel);
    }

    public Task<TimeSpan?> FailAsync(Job job, Exception error)
    {
        job.Error = error.GetType().Name;
        return Task.FromResult(Pause);
    }
}
