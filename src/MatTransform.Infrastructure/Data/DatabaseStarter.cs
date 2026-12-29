using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace MatTransform.Infrastructure.Data;

/// <summary>Brings the database up to date at the start and says whether it answers.</summary>
public sealed class DatabaseStarter(AppDbContext db, ILogger<DatabaseStarter> log)
{
    private const int StartLock = 7129;
    private const int Tries = 20;
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(3);

    /// <summary>Applies the migrations. In a stack the database may come up later than the app, so it tries for a minute.</summary>
    /// <exception cref="DatabaseStartException">The database does not answer, refuses, or does not fit this program.</exception>
    public async Task StartAsync(CancellationToken cancel = default)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await MigrateAsync(cancel);
                return;
            }
            catch (Exception ex) when (CauseOf(ex) is { } cause)
            {
                if (attempt == Tries || !MayPass(cause))
                {
                    throw new DatabaseStartException($"The database cannot be used: {cause.Message}", ex);
                }

                log.LogWarning("The database does not answer yet, try {Attempt}: {Message}", attempt, cause.Message);
                await Task.Delay(Pause, cancel);
            }
        }
    }

    public Task<bool> IsAnsweringAsync(CancellationToken cancel = default) => db.Database.CanConnectAsync(cancel);

    private async Task MigrateAsync(CancellationToken cancel)
    {
        await CreateAsync(cancel);

        // two containers that start at the same time: the second one waits and finds everything done
        await db.Database.OpenConnectionAsync(cancel);
        try
        {
            await db.Database.ExecuteSqlAsync($"select pg_advisory_lock({StartLock})", cancel);
            await db.GetService<IHistoryRepository>().CreateIfNotExistsAsync(cancel); // asking a new database for its history would write an error into the log
            var applied = (await db.Database.GetAppliedMigrationsAsync(cancel)).ToList();
            var unknown = applied.Except(db.Database.GetMigrations()).LastOrDefault();
            if (unknown is not null)
            {
                if (!applied.Intersect(db.Database.GetMigrations()).Any()) // not one step of the way is ours, so there is no newer version to start either
                {
                    throw new DatabaseStartException("The database was made by a test version from before the first release, and nothing leads from there to this program. Nothing was changed. Start with a new, empty database.");
                }

                // going on could damage what this version does not know
                throw new DatabaseStartException($"The database is newer than this program: it already has the change {unknown}. Nothing was changed. Start the newer version again.");
            }

            await ApplyAsync(cancel);
        }
        finally
        {
            if (db.Database.GetDbConnection().State == ConnectionState.Open) // a lost connection has let go of the lock
            {
                await db.Database.ExecuteSqlAsync($"select pg_advisory_unlock({StartLock})", CancellationToken.None);
            }

            await db.Database.CloseConnectionAsync();
        }
    }

    private async Task CreateAsync(CancellationToken cancel)
    {
        var creator = db.GetService<IRelationalDatabaseCreator>();
        if (await creator.ExistsAsync(cancel))
        {
            return;
        }

        try
        {
            await creator.CreateAsync(cancel);
        }
        catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.DuplicateDatabase or PostgresErrorCodes.UniqueViolation)
        {
            log.LogInformation("Another program has just made the database.");
        }
    }

    private async Task ApplyAsync(CancellationToken cancel)
    {
        try
        {
            await db.Database.MigrateAsync(cancel);
        }
        catch (PostgresException ex) when (!MayPass(ex))
        {
            var change = (await db.Database.GetPendingMigrationsAsync(cancel)).FirstOrDefault();
            throw new DatabaseStartException($"The change {change} does not fit the database: {ex.Message}", ex);
        }
    }

    /// <summary>What the database or the way to it says. Entity Framework wraps what may pass into an exception of its own.</summary>
    private static NpgsqlException? CauseOf(Exception ex) => ex as NpgsqlException ?? (ex as InvalidOperationException)?.InnerException as NpgsqlException;

    /// <summary>
    /// Whether waiting may help: the server cannot be reached, is starting or stopping. A wrong password, a missing right or a change that fails stays the same however long
    /// one waits.
    /// </summary>
    private static bool MayPass(NpgsqlException ex) =>
        ex is not PostgresException { IsTransient: false, SqlState: not (PostgresErrorCodes.AdminShutdown or PostgresErrorCodes.CrashShutdown) };
}
