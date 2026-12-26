using MatTransform.Core.Accounts;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Settings;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace MatTransform.Tests.Services.Data;

/// <summary>How the program starts with the database it finds.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class DatabaseStarterTests(TestDatabases databases)
{
    [DbFact]
    public async Task Two_programs_that_start_at_the_same_moment_make_one_database()
    {
        var connection = await databases.CreateAsync(migrated: false);
        try
        {
            await Task.WhenAll(StartAsync(connection), StartAsync(connection), StartAsync(connection));
            await using var db = TestDatabases.Open(connection);
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            Assert.Equal(1, await db.Settings.CountAsync());
        }
        finally
        {
            await TestDatabases.DropAsync(connection);
        }
    }

    [DbFact]
    public async Task A_database_of_a_newer_program_is_left_alone()
    {
        var connection = await databases.CreateAsync();
        try
        {
            await using (var db = TestDatabases.Open(connection))
            {
                await db.Database.ExecuteSqlRawAsync(db.GetService<IHistoryRepository>().GetInsertScript(new HistoryRow("99990101000000_Later", "99.0.0")));
            }

            var refused = await Assert.ThrowsAsync<NewerDatabaseException>(() => StartAsync(connection));
            Assert.Contains("99990101000000_Later", refused.Message, StringComparison.Ordinal);
        }
        finally
        {
            await TestDatabases.DropAsync(connection);
        }
    }

    [DbFact]
    public async Task The_model_and_the_migrations_say_the_same()
    {
        var connection = await databases.CreateAsync();
        await using (var db = TestDatabases.Open(connection))
        {
            Assert.False(db.Database.HasPendingModelChanges(), "A migration is missing.");
        }

        await TestDatabases.DropAsync(connection);
    }

    private static async Task StartAsync(string connection)
    {
        await using var db = TestDatabases.Open(connection);
        await new DatabaseStarter(db, NullLogger<DatabaseStarter>.Instance).StartAsync();
    }
}

/// <summary>What every table has in common.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class RowTests(TestApp app) : IClassFixture<TestApp>
{
    [DbFact]
    public async Task Every_change_says_when_and_by_whom()
    {
        var person = await app.AddPersonAsync("Audit");
        var made = await app.WithDbAsync(db => db.Accounts.SingleAsync(x => x.Id == person.Id));
        Assert.Equal((0, 0), (made.CreateUserId, made.UpdateUserId));

        app.Clock.Move(TimeSpan.FromHours(1));
        await app.WithAsync(async sp =>
        {
            sp.GetRequiredService<CurrentAccount>().Id = person.Id;
            await sp.GetRequiredService<AccountService>().SaveProfileAsync(person, "Changed", "de");
        });
        var changed = await app.WithDbAsync(db => db.Accounts.SingleAsync(x => x.Id == person.Id));
        Assert.Equal((made.CreateDate, 0, person.Id), (changed.CreateDate, changed.CreateUserId, changed.UpdateUserId));
        Assert.True(changed.UpdateDate - made.UpdateDate >= TimeSpan.FromHours(1));
    }

    [DbFact]
    public async Task Of_two_changes_to_the_same_row_the_later_one_is_told()
    {
        var person = await app.AddPersonAsync("Twice");
        await app.WithDbAsync(async slow =>
        {
            var account = await slow.Accounts.SingleAsync(x => x.Id == person.Id);
            await app.WithAsync(sp => sp.GetRequiredService<AccountService>().SaveThemeAsync(person, Themes.Dark));
            account.Name = "Late";
            await Assert.ThrowsAsync<ConflictException>(() => slow.SaveAsync(default));
            return 0;
        });
    }

    [DbFact]
    public async Task The_settings_are_there_from_the_start_and_only_once()
    {
        var setting = await app.WithAsync(sp => sp.GetRequiredService<SettingService>().GetAsync());
        Assert.Equal((50, false, null), (setting.KeepDeliveries, setting.Seeded, setting.PublicUrl));
        await Assert.ThrowsAsync<DbUpdateException>(() => app.WithDbAsync(async db =>
        {
            db.Settings.Add(new() { Id = 2 });
            await db.SaveChangesAsync();
            return 0;
        }));
    }
}
