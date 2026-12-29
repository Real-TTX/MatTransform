using System.Data;
using System.Data.Common;
using System.Globalization;
using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Backup;
using MatTransform.Core.Log;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Files;
using MatTransform.Infrastructure.Log;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Backup;

/// <summary>Why a backup could not be made. The names are stored; each has its sentence <c>BackupTrouble.&lt;name&gt;</c>.</summary>
public enum BackupTrouble
{
    DiskFull,

    /// <summary>The folder cannot be written into.</summary>
    Folder,
    TooLarge,

    /// <summary>It was written and could not be read again.</summary>
    Unreadable,
    Database,

    /// <summary>The program was ended while it made one, and more than once.</summary>
    Stopped,
    Other,
}

/// <summary>There is no backup, and the reason is known.</summary>
internal sealed class BackupException(BackupTrouble trouble, Exception? inner = null) : Exception($"The backup could not be made: {trouble}.", inner)
{
    public BackupTrouble Trouble { get; } = trouble;
}

/// <summary>Makes a backup of the whole installation, reads it again and only then puts it to the others.</summary>
public sealed class BackupMaker(AppDbContext db, InstallationReader installation, BackupStore store, LogWriter log, TimeProvider clock)
{
    /// <summary>What the hard disk answers when it is full, on Linux and on Windows.</summary>
    private static readonly int[] Full = [28, unchecked((int)0x80070070), unchecked((int)0x80070027)];

    /// <summary>So many versions of each profile. When that is too much for one file, fewer of the old ones are better than no backup.</summary>
    private static readonly int[] Versions = [Limits.VersionsInABackup, 5, 1];

    /// <summary>Room for what comes behind the last profile: the end and the fingerprint.</summary>
    private const int End = 200;

    /// <param name="actor">Nobody when it is made by itself.</param>
    /// <returns>What it is called.</returns>
    /// <exception cref="BackupException">It could not be made. The folder is as it was.</exception>
    internal async Task<string> MakeAsync(BackupOccasion occasion, Person? actor, CancellationToken cancel)
    {
        try
        {
            try
            {
                return await MakeAsync(occasion, actor, [], cancel);
            }
            catch (RuleException ex) when (ex.Key == "Rule.BackupProfile") // one that is damaged must not cost all others their backup
            {
                return await MakeAsync(occasion, actor, [.. ex.Values.Cast<string>()], cancel);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException && ex is not BackupException)
        {
            throw new BackupException(TroubleOf(ex), ex);
        }
    }

    /// <param name="without">The names of profiles that cannot be in it.</param>
    private async Task<string> MakeAsync(BackupOccasion occasion, Person? actor, IReadOnlyList<string> without, CancellationToken cancel)
    {
        var (file, versions) = await WriteAsync(without, cancel);
        using (file)
        {
            await using (var written = new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            {
                BackupReader.Read(written, clock.GetUtcNow().UtcDateTime);
            }

            var name = store.Keep(file, occasion);
            store.Clear();
            log.Add(LogAction.BackupMade, Severity.Info, actor, name);
            if (versions < Limits.VersionsInABackup)
            {
                log.Add(LogAction.BackupShort, Severity.Warning, actor, versions.ToString(CultureInfo.InvariantCulture));
            }

            if (without.Count > 0)
            {
                log.Add(LogAction.BackupWithout, Severity.Warning, actor, string.Join(", ", without));
            }

            await db.SaveChangesAsync(CancellationToken.None);
            return name;
        }
    }

    /// <returns>The file, and how many versions of each profile are in it at most.</returns>
    private async Task<(StagedFile File, int Versions)> WriteAsync(IReadOnlyList<string> without, CancellationToken cancel)
    {
        foreach (var versions in Versions)
        {
            var file = store.Stage();
            try
            {
                if (await FitsAsync(file, versions, without, cancel))
                {
                    file.Finish();
                    return (file, versions);
                }
            }
            catch (Exception)
            {
                await file.DisposeAsync();
                throw;
            }

            await file.DisposeAsync();
        }

        throw new BackupException(BackupTrouble.TooLarge);
    }

    /// <summary>All of it is read at the same moment, whatever people change in the meantime.</summary>
    /// <returns>False when it becomes too large.</returns>
    private async Task<bool> FitsAsync(StagedFile file, int versions, IReadOnlyList<string> without, CancellationToken cancel)
    {
        await using var moment = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancel);
        using var writer = new BackupWriter(file, await installation.HeadAsync(cancel));
        foreach (var id in await installation.ProfilesAsync(cancel))
        {
            var profile = await installation.ProfileAsync(id, versions, cancel);
            if (!without.Contains(profile.Name))
            {
                writer.Add(profile);
            }

            if (file.Length > store.Most - End)
            {
                return false;
            }
        }

        writer.Finish();
        return true;
    }

    private static BackupTrouble TroubleOf(Exception error) => error switch
    {
        RuleException { Key: "Rule.BackupTooLarge" } => BackupTrouble.TooLarge,
        RuleException => BackupTrouble.Unreadable,
        DiskFullException => BackupTrouble.DiskFull,
        IOException io when Full.Contains(io.HResult) => BackupTrouble.DiskFull,
        IOException or UnauthorizedAccessException => BackupTrouble.Folder,
        DbException or DbUpdateException or InvalidOperationException { InnerException: DbException } => BackupTrouble.Database,
        _ => BackupTrouble.Other,
    };
}
