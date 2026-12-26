using MatTransform.Core.Jobs;
using MatTransform.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace MatTransform.Infrastructure.Jobs;

/// <summary>
/// Takes jobs out of the table and works through them. A job is held for two minutes, and held again and again while the work goes on. When the process dies, the next one takes
/// the job over after that time. <see cref="Job.Attempt"/> is the receipt: whoever comes back too late changes nothing.
/// </summary>
internal sealed class JobRunner(IServiceScopeFactory scopes, TimeProvider clock, ILogger<JobRunner> log)
{
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);

    /// <summary>How often the job is held anew.</summary>
    internal TimeSpan Renewal { get; init; } = TimeSpan.FromSeconds(30);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>Does the next job of the lane.</summary>
    /// <returns>False when there is none.</returns>
    public async Task<bool> RunNextAsync(string lane, CancellationToken stop)
    {
        if (await ClaimAsync(lane, stop) is not { } job)
        {
            return false;
        }

        using var ours = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var holding = HoldAsync(job, ours);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await HandlerOf(scope, job).RunAsync(job, ours.Token);
        }
        catch (Exception) when (stop.IsCancellationRequested)
        {
            await PutBackAsync(job); // as if nobody had touched it: a restart costs no try
            return true;
        }
        catch (Exception) when (ours.IsCancellationRequested)
        {
            log.LogWarning("The job {Kind} {Id} took too long, somebody else has it now.", job.Kind, job.Id);
            return true;
        }
        catch (Exception ex) // whatever goes wrong in a job must not end the runner
        {
            await FailAsync(job, ex);
            return true;
        }
        finally
        {
            await ours.CancelAsync();
            await holding;
        }

        await using var last = scopes.CreateAsyncScope();
        await Mine(last, job).ExecuteDeleteAsync(CancellationToken.None);
        return true;
    }

    private async Task<Job?> ClaimAsync(string lane, CancellationToken cancel)
    {
        var (now, until) = (Now, Now + Lease);
        await using var scope = scopes.CreateAsyncScope();
        var claimed = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Jobs.FromSql(
            $"""
            update "Job" set "State" = {JobState.Running}, "LockedUntil" = {until}, "Attempt" = "Attempt" + 1, "Lost" = "Lost" + case when "State" = {JobState.Running} then 1 else 0 end
            where "Id" = (
              select "Id" from "Job"
              where "Lane" = {lane} and (("State" = {JobState.Waiting} and "RunAt" <= {now}) or ("State" = {JobState.Running} and "LockedUntil" < {now}))
              order by "RunAt", "Id" limit 1 for update skip locked)
            returning *
            """).AsNoTracking().ToListAsync(cancel);
        return claimed.SingleOrDefault();
    }

    /// <summary>Keeps the job while the work goes on. When somebody else has it by now, the work is called off: it must not be done twice at the same time.</summary>
    private async Task HoldAsync(Job job, CancellationTokenSource ours)
    {
        while (true)
        {
            try
            {
                await Task.Delay(Renewal, ours.Token);
                var until = Now + Lease;
                await using var scope = scopes.CreateAsyncScope();
                if (await Mine(scope, job).ExecuteUpdateAsync(set => set.SetProperty(x => x.LockedUntil, until), ours.Token) == 0)
                {
                    await ours.CancelAsync();
                    return;
                }
            }
            catch (OperationCanceledException) when (ours.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException)
            {
                log.LogWarning("The job {Kind} {Id} cannot be held at the moment: {Message}", job.Kind, job.Id, ex.Message); // it lasts for some more rounds
            }
        }
    }

    private async Task FailAsync(Job job, Exception error)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var again = await HandlerOf(scope, job).FailAsync(job, error);
        log.LogWarning("The job {Kind} {Id} failed, try {Attempt}, {Next}: {Message}", job.Kind, job.Id, job.Attempt, again is null ? "for good" : "again later", error.Message);

        await using var work = await db.Database.BeginTransactionAsync();
        var (state, runAt) = again is { } pause ? (JobState.Waiting, Now + pause) : (JobState.Failed, job.RunAt);
        if (await CloseAsync(scope, job, set => set.SetProperty(x => x.State, state).SetProperty(x => x.RunAt, runAt).SetProperty(x => x.Error, job.Error)) > 0)
        {
            await db.SaveChangesAsync();
            await work.CommitAsync(CancellationToken.None);
        }
    }

    private async Task PutBackAsync(Job job)
    {
        await using var scope = scopes.CreateAsyncScope();
        await CloseAsync(scope, job, set => set.SetProperty(x => x.State, JobState.Waiting).SetProperty(x => x.Attempt, job.Attempt - 1));
    }

    private static async Task<int> CloseAsync(AsyncServiceScope scope, Job job, Action<UpdateSettersBuilder<Job>> change)
    {
        // of the same work only one may wait; when it has been ordered anew in the meantime, that one will do
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return job.Subject is { } subject && await db.Jobs.AnyAsync(x => x.Kind == job.Kind && x.Subject == subject && x.State == JobState.Waiting)
            ? await Mine(scope, job).ExecuteDeleteAsync()
            : await Mine(scope, job).ExecuteUpdateAsync(set => change(set.SetProperty(x => x.LockedUntil, (DateTime?)null)));
    }

    private static IJobHandler HandlerOf(AsyncServiceScope scope, Job job) => scope.ServiceProvider.GetServices<IJobHandler>().Single(handler => handler.Kind == job.Kind);

    private static IQueryable<Job> Mine(AsyncServiceScope scope, Job job) =>
        scope.ServiceProvider.GetRequiredService<AppDbContext>().Jobs.Where(x => x.Id == job.Id && x.State == JobState.Running && x.Attempt == job.Attempt);
}
