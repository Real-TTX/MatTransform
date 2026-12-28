using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Jobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Support;

/// <summary>Lets things happen at the same moment, in an order that the test decides.</summary>
internal static class Locks
{
    /// <summary>Holds something while the others line up behind it, and lets go then.</summary>
    /// <param name="hold">May change something too.</param>
    /// <param name="line">Gets what waits until so many of them stand still.</param>
    /// <param name="stays">What was changed holds from then on. Otherwise it is taken back.</param>
    public static Task WhileAsync(this TestApp app, FormattableString hold, Func<Func<int, Task>, Task> line, bool stays = false) => app.WithDbAsync(async db =>
    {
        await using var work = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlAsync(hold);
        await line(count => WaitingAsync(db, count));
        await (stays ? work.CommitAsync() : work.RollbackAsync());
        return true;
    });

    /// <summary>Does something after a list was calculated and before its result is stored.</summary>
    public static async Task BetweenAsync(this TestApp app, long delivery, Func<Task> work)
    {
        Task? run = null;
        await app.WhileAsync($"""select 1 from "Delivery" where "Id" = {delivery} for update""", async waiting =>
        {
            run = app.WorkAsync("files");
            await waiting(1);
            await work();
        });
        await run!;
    }

    /// <summary>Only the next job, like reading a list without calculating it.</summary>
    public static Task<bool> NextAsync(this TestApp app, CancellationToken stop = default) => app.WithAsync(sp => sp.GetRequiredService<JobRunner>().RunNextAsync("files", stop));

    private static async Task WaitingAsync(AppDbContext db, int count)
    {
        for (var i = 0; await db.Database.SqlQuery<int>($"""select count(*)::int as "Value" from pg_stat_activity where datname = current_database() and wait_event_type = 'Lock'""").SingleAsync() < count; i++)
        {
            Assert.True(i < 200, "Nobody waits.");
            await Task.Delay(25);
            await db.Database.ExecuteSqlAsync($"select pg_stat_clear_snapshot()"); // a transaction sees the same picture for ever
        }
    }
}
