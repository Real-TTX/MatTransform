using MatTransform.Engine.Rules;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Engine.Mapping;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Accounts;
using MatTransform.Core.Common;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Settings;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace MatTransform.Tests.Services.Data;

/// <summary>How the program starts with the database it finds.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class DatabaseStarterTests(TestDatabases databases)
{
    private static readonly Warned NeverWarned = new(() => Assert.Fail("It waits for something that does not get better."));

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

            var refused = await Assert.ThrowsAsync<DatabaseStartException>(() => StartAsync(connection));
            Assert.Contains("99990101000000_Later", refused.Message, StringComparison.Ordinal);
        }
        finally
        {
            await TestDatabases.DropAsync(connection);
        }
    }

    [DbFact]
    public async Task A_change_that_does_not_fit_is_named_at_once()
    {
        var connection = await databases.CreateAsync(migrated: false);
        try
        {
            await using var db = TestDatabases.Open(connection);
            await db.Database.ExecuteSqlRawAsync("create table \"Account\" (\"Id\" int)");
            var refused = await Assert.ThrowsAsync<DatabaseStartException>(() => StartAsync(connection, NeverWarned));
            Assert.Contains("_Initial does not fit the database", refused.Message, StringComparison.Ordinal);
        }
        finally
        {
            await TestDatabases.DropAsync(connection);
        }
    }

    [DbFact]
    public async Task A_server_that_refuses_is_named_at_once()
    {
        var connection = await databases.CreateAsync(migrated: false);
        var refused = await Assert.ThrowsAsync<DatabaseStartException>(() => StartAsync(new NpgsqlConnectionStringBuilder(connection) { Username = "no_such_person" }.ConnectionString, NeverWarned));
        Assert.Contains("The database cannot be used", refused.Message, StringComparison.Ordinal);
        await TestDatabases.DropAsync(connection);
    }

    [Fact]
    public async Task A_server_that_does_not_answer_yet_is_waited_for()
    {
        using var ended = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => StartAsync("Host=127.0.0.1;Port=1;Database=mattransform;Username=mattransform", new Warned(ended.Cancel), ended.Token));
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

    /// <summary>Before a supplier could have only one profile, two people could make one at the same moment.</summary>
    [DbFact]
    public async Task Profiles_with_the_same_supplier_are_told_apart_when_the_program_is_renewed()
    {
        var connection = await databases.CreateAsync(migrated: false);
        try
        {
            await using var db = TestDatabases.Open(connection);
            var migrations = db.Database.GetMigrations().ToList();
            await db.GetService<IMigrator>().MigrateAsync(migrations[migrations.FindIndex(name => name.EndsWith("_OneProfilePerSupplier", StringComparison.Ordinal)) - 1]);
            foreach (var name in new[] { "Falkner", "falkner", "Falkner (2)", "Pellin", "FALKNER", "" , "  ", new string('x', 100), new string('X', 100) })
            {
                await db.Database.ExecuteSqlAsync($"""
                    with list as (insert into "Delivery" ("FileName", "Size", "Sha256", "State", "CreateDate", "PersonName") values ('Falkner.csv', 1, '', {DeliveryState.Choosing}, now(), 'Ada') returning "Id")
                    insert into "ProfileDraft" ("Name", "DeliveryId", "Content", "Format", "Revision", "CreateDate", "UpdateDate", "CreateUserId", "UpdateUserId") select {name}, "Id", {"{}"}::json, 1, 1, now(), now(), 0, 0 from list
                    """);
            }

            await db.Database.ExecuteSqlAsync($"""insert into "ProfileDraft" ("Name", "Content", "Format", "Revision", "CreateDate", "UpdateDate", "CreateUserId", "UpdateUserId") values ('Tannhof', {"{}"}::json, 1, 1, now(), now(), 0, 0)"""); // its list is gone

            await StartAsync(connection);
            var names = await db.Drafts.OrderBy(x => x.Id).Select(x => new { x.Name, x.NameKey }).ToListAsync();
            Assert.Equal(["Falkner", "falkner (3)", "Falkner (2)", "Pellin", "FALKNER (4)"], names.Take(5).Select(one => one.Name));
            Assert.DoesNotContain("Tannhof", names.Select(one => one.Name));
            Assert.Equal(names.Count, names.Select(one => one.NameKey).Distinct().Count());
            Assert.All(names, one => Assert.Equal(NameKey.Of(one.Name), one.NameKey));
        }
        finally
        {
            await TestDatabases.DropAsync(connection);
        }
    }

    /// <summary>Until then every list waited for a person, whatever stood in the profile, and nobody could see it there.</summary>
    [DbFact]
    public async Task A_profile_from_before_goes_on_asking_when_the_program_is_renewed()
    {
        var connection = await databases.CreateAsync(migrated: false);
        try
        {
            await using var db = TestDatabases.Open(connection);
            var migrations = db.Database.GetMigrations().ToList();
            await db.GetService<IMigrator>().MigrateAsync(migrations[migrations.FindIndex(name => name.EndsWith("_KnownDeliveries", StringComparison.Ordinal)) - 1]);
            var content = new ProfileContent(new Profile { Fields = [new FieldMapping("a", "\"alwaysAsk\":false") { Steps = [new PutInFront("\"alwaysAsk\":false")] }] }, "shop", ["o"]);
            var text = EngineJson.Write(content);
            var input = EngineJson.Write(new RunInput(content.Profile, [], new Dictionary<string, RuleContent>(), new Dictionary<string, string>(), [], []));
            var empty = EngineJson.Write(ResultSample.None);
            var held = EngineJson.Write(HeldRows.None);
            await db.Database.ExecuteSqlAsync($"""
                insert into "Target" ("Id", "Key", "Name", "NameKey", "TechnicalName", "Fields", "Words", "Format", "CreateDate", "UpdateDate", "CreateUserId", "UpdateUserId")
                  overriding system value values (1, 'shop', 'Webshop', 'webshop', 'articles', {EngineJson.Write(FieldList.Empty)}::json, {EngineJson.Write(WordList.New)}::json, 1, now(), now(), 0, 0);
                insert into "SupplierProfile" ("Id", "Key", "Name", "NameKey", "TargetId", "KnownColumns", "CreateDate", "UpdateDate", "CreateUserId", "UpdateUserId")
                  overriding system value values (1, 'p', 'Falkner', 'falkner', 1, '["a"]', now(), now(), 0, 0);
                insert into "ProfileVersion" ("Id", "ProfileId", "Number", "Content", "Format", "Title", "DraftId", "AuthorName", "CreateDate")
                  overriding system value values (1, 1, 1, {text}::json, 1, {EngineJson.Write(VersionTitle.First)}::json, 1, 'Ada', now());
                update "SupplierProfile" set "CurrentVersionId" = 1;
                insert into "ProfileDraft" ("ProfileId", "BaseVersionId", "Name", "NameKey", "Content", "Format", "Revision", "CreateDate", "UpdateDate", "CreateUserId", "UpdateUserId")
                  values (1, 1, 'Falkner', 'falkner', {text}::json, 1, 1, now(), now(), 0, 0);
                insert into "Delivery" ("Id", "FileName", "Size", "Sha256", "State", "CreateDate", "PersonName", "ProfileId") overriding system value values (1, 'Falkner.csv', 1, '', {DeliveryState.Done}, now(), 'Ada', 1);
                insert into "DeliveryRun" ("Id", "DeliveryId", "VersionId", "VersionNumber", "AppVersion", "StartedAt", "EndedAt", "Read", "Good", "HeldBack", "Dropped", "Findings", "Rules", "Reasons", "Sample", "Held", "Input", "Seen")
                  overriding system value values (1, 1, 1, 1, '0', now(), now(), 1, 1, 0, 0, '[]', '[]', '[]', {empty}::json, {held}::json, {input}::json, 'x');
                update "Delivery" set "RunId" = 1, "WrittenRunId" = 1;
                """);

            await StartAsync(connection);
            var version = await db.Versions.SingleAsync();
            var draft = await db.Drafts.SingleAsync();
            Assert.Equal(EngineJson.Write(content with { AlwaysAsk = true }), EngineJson.Write(version.Content)); // and nothing else has changed
            Assert.Empty(VersionDiff.Between(version.Content, draft.Content));
            var (delivery, run) = (await db.Deliveries.SingleAsync(), await db.Runs.SingleAsync());
            Assert.Equal((0, null, 0, "", null), (delivery.Answers.Count, delivery.ReadColumns, run.Levels.Count, run.Basis, run.Supplier));
            Assert.Equal((0, false), (run.Articles.Rows.Count, run.ByItself));
            Assert.Null((await db.Profiles.SingleAsync()).Description);
        }
        finally
        {
            await TestDatabases.DropAsync(connection);
        }
    }

    private static async Task StartAsync(string connection, ILogger<DatabaseStarter>? log = null, CancellationToken cancel = default)
    {
        await using var db = TestDatabases.Open(connection);
        await new DatabaseStarter(db, log ?? NullLogger<DatabaseStarter>.Instance).StartAsync(cancel);
    }

    /// <summary>A log that says when something is written into it.</summary>
    private sealed class Warned(Action happens) : ILogger<DatabaseStarter>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => happens();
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
        var setting = await app.WithDbAsync(db => db.Settings.SingleAsync());
        Assert.Equal((50, false, null), (setting.KeepDeliveries, setting.Seeded, setting.PublicUrl));
        await Assert.ThrowsAsync<DbUpdateException>(() => app.WithDbAsync(async db =>
        {
            db.Settings.Add(new() { Id = 2 });
            await db.SaveChangesAsync();
            return 0;
        }));
    }
}
