using System.Text;
using MatTransform.Core.Accounts;
using MatTransform.Core.Backup;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Backup;
using MatTransform.Infrastructure.Housekeeping;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace MatTransform.Tests.Support;

/// <summary>Makes backups and restores them, the way the pages do it.</summary>
internal static class Backups
{
    public static Task<Person> ManagerAsync(this TestApp app) => app.AddPersonAsync("Keeps" + Guid.NewGuid().ToString("N")[..8], AppRole.Administrator);

    public static Task BackupsAsync(this TestApp app, Func<BackupService, Task> work) => app.WithAsync(sp => work(sp.GetRequiredService<BackupService>()));

    public static Task<T> BackupsAsync<T>(this TestApp app, Func<BackupService, Task<T>> work) => app.WithAsync(sp => work(sp.GetRequiredService<BackupService>()));

    public static Task<T> RestoreAsync<T>(this TestApp app, Func<RestoreService, Task<T>> work) => app.WithAsync(sp => work(sp.GetRequiredService<RestoreService>()));

    public static Task CareAsync(this TestApp app) => new Housekeeper(app.Scopes, app.Clock, NullLogger<Housekeeper>.Instance).ClearAsync(CancellationToken.None);

    /// <summary>The files in the folder, the newest first.</summary>
    public static IReadOnlyList<BackupLine> BackupFiles(this TestApp app)
    {
        using var scope = app.Scopes.CreateScope();
        return scope.ServiceProvider.GetRequiredService<BackupStore>().List();
    }

    /// <summary>Makes a backup by hand.</summary>
    /// <returns>What it is called.</returns>
    public static async Task<string> BackUpAsync(this TestApp app, Person actor)
    {
        var before = app.BackupFiles().Select(line => line.Name).ToHashSet();
        await app.BackupsAsync(backups => backups.MakeAsync(actor));
        return app.BackupFiles().Single(line => !before.Contains(line.Name)).Name;
    }

    public static Task<byte[]> BytesAsync(this TestApp app, string name) => File.ReadAllBytesAsync(Path.Combine(app.DataFolder, "backups", name));

    /// <summary>A backup of all there is, read.</summary>
    public static async Task<BackupContent> ContentAsync(this TestApp app, Person actor) => Read(await app.BytesAsync(await app.BackUpAsync(actor)));

    public static BackupContent Read(byte[] file)
    {
        using var stream = new MemoryStream(file);
        return BackupReader.Read(stream, DateTime.UtcNow.AddYears(50));
    }

    public static byte[] Write(BackupContent content)
    {
        using var stream = new MemoryStream();
        using (var writer = new BackupWriter(stream, content))
        {
            writer.Finish();
        }

        return stream.ToArray();
    }

    /// <summary>Everything that people set up, without the moment. Two installations are the same when this is.</summary>
    public static string Text(BackupContent content) => Encoding.UTF8.GetString(Write(content with { Created = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc) }));

    public static Task<string> SendAsync(this TestApp app, Person actor, byte[] file) => app.RestoreAsync(async restore =>
    {
        using var stream = new MemoryStream(file);
        return await restore.ReceiveAsync(actor, stream);
    });

    /// <summary>Sends a file, looks at it and takes these areas; all when none is named.</summary>
    public static async Task<RestoreDone> RestoreAsync(this TestApp app, Person actor, byte[] file, params RestoreArea[] areas)
    {
        var source = new RestoreSource(null, await app.SendAsync(actor, file));
        var view = await app.RestoreAsync(restore => restore.LookAsync(actor, source));
        return await app.RestoreAsync(restore => restore.RestoreAsync(actor, source, areas.Length == 0 ? RestorePlan.AllAreas : areas.ToHashSet(), view.Seen));
    }
}
