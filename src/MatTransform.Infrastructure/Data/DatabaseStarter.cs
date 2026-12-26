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
    /// <exception cref="NewerDatabaseException">A newer version of the program has used this database.</exception>
    public async Task StartAsync(CancellationToken cancel = default)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await MigrateAsync(cancel);
                return;
            }
            catch (NpgsqlException ex) when (attempt < Tries && !IsRefused(ex))
            {
                log.LogWarning("The database does not answer yet, try {Attempt}: {Message}", attempt, ex.Message);
                await Task.Delay(Pause, cancel);
            }
        }
    }

    public Task<bool> IsAnsweringAsync(CancellationToken cancel = default) => db.Database.CanConnectAsync(cancel);

    private async Task MigrateAsync(CancellationToken cancel)
    {
        var creator = db.GetService<IRelationalDatabaseCreator>();
        if (!await creator.ExistsAsync(cancel))
        {
            await creator.CreateAsync(cancel);
        }

        // two containers that start at the same time: the second one waits and finds everything done
        await db.Database.OpenConnectionAsync(cancel);
        try
        {
            await db.Database.ExecuteSqlAsync($"select pg_advisory_lock({StartLock})", cancel);
            await db.GetService<IHistoryRepository>().CreateIfNotExistsAsync(cancel); // asking a new database for its history would write an error into the log
            var unknown = (await db.Database.GetAppliedMigrationsAsync(cancel)).Except(db.Database.GetMigrations()).LastOrDefault();
            if (unknown is not null)
            {
                throw new NewerDatabaseException(unknown);
            }

            await db.Database.MigrateAsync(cancel);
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

    /// <summary>Wrong password or no right to do this: waiting does not help.</summary>
    private static bool IsRefused(NpgsqlException ex) => ex is PostgresException { SqlState: PostgresErrorCodes.InvalidPassword or PostgresErrorCodes.InsufficientPrivilege };
}
