using MatTransform.Core.Jobs;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Jobs;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace MatTransform.Tests.Services.Jobs;

/// <summary>Whatever happens to the process or the network, a job is done, and not twice at the same time.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class JobTests(WorkApp app) : IClassFixture<WorkApp>, IAsyncLifetime
{
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);

    public Task InitializeAsync()
    {
        app.Work.Reset();
        return TestDatabases.Missing is null ? app.WithDbAsync(db => db.Jobs.ExecuteDeleteAsync()) : Task.CompletedTask;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [DbFact]
    public async Task A_job_is_done_once_and_leaves_nothing_behind()
    {
        await AddAsync();
        Assert.True(await Runner().RunNextAsync(TestWork.Name, CancellationToken.None));
        Assert.False(await Runner().RunNextAsync(TestWork.Name, CancellationToken.None));
        Assert.Equal(1, app.Work.Runs);
        Assert.Empty(await JobsAsync());
    }

    [DbFact]
    public async Task Two_runners_share_many_jobs_and_do_none_twice()
    {
        for (var i = 1; i <= 40; i++)
        {
            await AddAsync(i);
        }

        await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
        {
            var runner = Runner();
            while (await runner.RunNextAsync(TestWork.Name, CancellationToken.None))
            {
            }
        }));
        Assert.Equal(Enumerable.Range(1, 40).Select(i => (long?)i), app.Work.Subjects.Order());
    }

    [DbFact]
    public async Task The_job_of_a_process_that_has_died_is_taken_over_and_counted_as_lost()
    {
        await AddAsync();
        await app.WithDbAsync(db => db.Jobs.ExecuteUpdateAsync(set => set // what a killed process leaves behind
            .SetProperty(x => x.State, JobState.Running).SetProperty(x => x.Attempt, 1).SetProperty(x => x.LockedUntil, app.Clock.GetUtcNow().UtcDateTime + Lease)));
        Assert.False(await Runner().RunNextAsync(TestWork.Name, CancellationToken.None));

        app.Clock.Move(Lease + TimeSpan.FromSeconds(1));
        Job? seen = null;
        app.Work.Do = (job, _) =>
        {
            seen = job;
            return Task.CompletedTask;
        };
        Assert.True(await Runner().RunNextAsync(TestWork.Name, CancellationToken.None));
        Assert.Equal((2, 1), (seen!.Attempt, seen.Lost));
        Assert.Empty(await JobsAsync());
    }

    [DbFact]
    public async Task Whoever_has_lost_the_job_stops_and_leaves_it_to_the_other_one()
    {
        await AddAsync();
        var (started, stopped) = (new TaskCompletionSource(), false);
        app.Work.Do = async (_, cancel) =>
        {
            started.SetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, cancel);
            }
            catch (OperationCanceledException)
            {
                stopped = true;
                throw;
            }
        };
        var first = Runner(TimeSpan.FromMilliseconds(100)).RunNextAsync(TestWork.Name, CancellationToken.None);
        await started.Task;
        await app.WithDbAsync(db => db.Jobs.ExecuteUpdateAsync(set => set.SetProperty(x => x.Attempt, x => x.Attempt + 1))); // somebody else has it now

        Assert.True(await first.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.True(stopped);
        Assert.Equal((JobState.Running, 2), Assert.Single(await JobsAsync()) is var job ? (job.State, job.Attempt) : default);
    }

    [DbFact]
    public async Task A_job_that_takes_longer_than_its_lease_is_held_on_to()
    {
        await AddAsync();
        var (started, go) = (new TaskCompletionSource(), new TaskCompletionSource());
        app.Work.Do = (_, _) =>
        {
            started.SetResult();
            return go.Task;
        };
        var first = Runner(TimeSpan.FromMilliseconds(50)).RunNextAsync(TestWork.Name, CancellationToken.None);
        await started.Task;
        app.Clock.Move(TimeSpan.FromSeconds(90));
        var limit = app.Clock.GetUtcNow().UtcDateTime + TimeSpan.FromSeconds(60);
        for (var i = 0; i < 200 && Assert.Single(await JobsAsync()).LockedUntil < limit; i++)
        {
            await Task.Delay(50);
        }

        app.Clock.Move(TimeSpan.FromSeconds(60)); // the first two minutes are over
        Assert.False(await Runner().RunNextAsync(TestWork.Name, CancellationToken.None));
        go.SetResult();
        Assert.True(await first);
        Assert.Empty(await JobsAsync());
    }

    [DbFact]
    public async Task When_the_program_stops_the_job_waits_as_if_nobody_had_touched_it()
    {
        await AddAsync();
        using var stop = new CancellationTokenSource();
        app.Work.Do = async (_, cancel) =>
        {
            await stop.CancelAsync();
            await Task.Delay(Timeout.Infinite, cancel);
        };
        await Runner().RunNextAsync(TestWork.Name, stop.Token);
        var job = Assert.Single(await JobsAsync());
        Assert.Equal((JobState.Waiting, 0, 0, null), (job.State, job.Attempt, job.Lost, job.LockedUntil));
    }

    [DbFact]
    public async Task After_an_error_it_tries_again_later_and_gives_up_in_the_end()
    {
        await AddAsync();
        app.Work.Do = (_, _) => throw new InvalidOperationException("no luck");
        app.Work.Pause = TimeSpan.FromMinutes(1);
        await Runner().RunNextAsync(TestWork.Name, CancellationToken.None);
        Assert.Equal((JobState.Waiting, "InvalidOperationException"), Assert.Single(await JobsAsync()) is var first ? (first.State, first.Error) : default);
        Assert.False(await Runner().RunNextAsync(TestWork.Name, CancellationToken.None));

        app.Clock.Move(TimeSpan.FromSeconds(61));
        app.Work.Pause = null;
        Assert.True(await Runner().RunNextAsync(TestWork.Name, CancellationToken.None));
        Assert.Equal((JobState.Failed, 2), Assert.Single(await JobsAsync()) is var last ? (last.State, last.Attempt) : default);
        Assert.False(await Runner().RunNextAsync(TestWork.Name, CancellationToken.None));
    }

    [DbFact]
    public async Task Work_that_was_ordered_anew_while_it_ran_is_not_put_back_a_second_time()
    {
        await AddAsync(7);
        app.Work.Pause = TimeSpan.Zero;
        app.Work.Do = async (_, _) =>
        {
            await AddAsync(7);
            throw new InvalidOperationException("no luck");
        };
        await Runner().RunNextAsync(TestWork.Name, CancellationToken.None);
        Assert.Equal((JobState.Waiting, 0), Assert.Single(await JobsAsync()) is var job ? (job.State, job.Attempt) : default);
    }

    [DbFact]
    public async Task Of_the_same_work_only_one_waits()
    {
        await AddAsync(8);
        await Assert.ThrowsAsync<DbUpdateException>(() => AddAsync(8));
        await AddAsync();
        await AddAsync(); // without a subject they have nothing to do with each other
        Assert.Equal(3, (await JobsAsync()).Count);
    }

    [DbFact]
    public async Task The_runner_is_woken_when_the_change_is_there()
    {
        await AddAsync();
        await app.WithAsync(async sp =>
        {
            var started = app.Clock.GetTimestamp();
            await sp.GetRequiredService<JobSignal>().WaitAsync(TestWork.Name, CancellationToken.None);
            Assert.True(app.Clock.GetElapsedTime(started) < TimeSpan.FromSeconds(2));
        });
    }

    private Task AddAsync(long? subject = null) => app.WithAsync(async sp =>
    {
        sp.GetRequiredService<JobQueue>().Add(TestWork.Name, TestWork.Name, subject, null);
        await sp.GetRequiredService<AppDbContext>().SaveChangesAsync();
    });

    private Task<List<Job>> JobsAsync() => app.WithDbAsync(db => db.Jobs.AsNoTracking().ToListAsync());

    /// <summary>A runner of its own is like another process.</summary>
    private JobRunner Runner(TimeSpan? renewal = null) => new(app.Scopes, app.Clock, NullLogger<JobRunner>.Instance) { Renewal = renewal ?? TimeSpan.FromSeconds(30) };
}
