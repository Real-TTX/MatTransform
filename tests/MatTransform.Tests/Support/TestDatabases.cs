using MatTransform.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MatTransform.Tests.Support;

/// <summary>A test that needs PostgreSQL. The login of an administrator there comes from <c>MATTRANSFORM_TEST_DB</c>; without it the test is skipped.</summary>
public sealed class DbFactAttribute : FactAttribute
{
    public DbFactAttribute() => Skip = TestDatabases.Missing;
}

/// <inheritdoc cref="DbFactAttribute"/>
public sealed class DbTheoryAttribute : TheoryAttribute
{
    public DbTheoryAttribute() => Skip = TestDatabases.Missing;
}

/// <summary>All tests with a database: they share one that is migrated and empty, and every class gets a copy of it.</summary>
[CollectionDefinition(Name)]
public sealed class DatabaseCollection : ICollectionFixture<TestDatabases>
{
    public const string Name = "database";
}

public sealed class TestDatabases : IAsyncLifetime
{
    private const string Variable = "MATTRANSFORM_TEST_DB";
    private static readonly string? Server = Environment.GetEnvironmentVariable(Variable);
    private readonly string _template = NewName();

    internal static string? Missing => string.IsNullOrEmpty(Server) ? $"{Variable} is not set." : null;

    public async Task InitializeAsync()
    {
        if (Missing is null)
        {
            await RunAsync($"create database {_template}");
            await using (var db = Open(Connection(_template)))
            {
                await db.Database.MigrateAsync();
            }

            NpgsqlConnection.ClearAllPools(); // a database somebody is connected to cannot be copied
        }
    }

    public Task DisposeAsync() => Missing is null ? DropAsync(Connection(_template)) : Task.CompletedTask;

    /// <summary>A database of its own: a copy of the migrated one, or one without anything.</summary>
    /// <returns>Its connection string.</returns>
    internal async Task<string> CreateAsync(bool migrated = true)
    {
        var name = NewName();
        await RunAsync($"create database {name} template {(migrated ? _template : "template0")}");
        return Connection(name);
    }

    internal static async Task DropAsync(string connection)
    {
        NpgsqlConnection.ClearAllPools();
        await RunAsync($"drop database if exists {new NpgsqlConnectionStringBuilder(connection).Database} with (force)");
    }

    internal static AppDbContext Open(string connection) => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options);

    private static string NewName() => "mattransform_" + Guid.NewGuid().ToString("N")[..12];

    private static string Connection(string name) => new NpgsqlConnectionStringBuilder(Server) { Database = name, MaxPoolSize = 30 }.ConnectionString;

    private static async Task RunAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(Server);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
