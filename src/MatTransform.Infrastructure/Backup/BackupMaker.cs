using System.Data;
using System.Data.Common;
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
    Other,
}

/// <summary>There is no backup, and the reason is known.</summary>
internal sealed class BackupException(BackupTrouble trouble, Exception? inner = null) : Exception($"The backup could not be made: {trouble}.", inner)
{
    public BackupTrouble Trouble { get; } = trouble;
}

/// <summary>Makes a backup of the whole installation, reads it again and only then puts it to the others.</summary>
public sealed class BackupMaker(AppDbContext db, InstallationReader installation, BackupStore store, LogWriter log)
{
    /// <summary>What the hard disk answers when it is full, on Linux and on Windows.</summary>
    private static readonly int[] Full = [28, unchecked((int)0x80070070), unchecked((int)0x80070027)];

    /// <param name="actor">Nobody when it is made by itself.</param>
    /// <returns>What it is called.</returns>
    /// <exception cref="BackupException">It could not be made. The folder is as it was.</exception>
    internal async Task<string> MakeAsync(BackupOccasion occasion, Person? actor, CancellationToken cancel)
    {
        try
        {
            using var file = store.Stage();
            await WriteAsync(file, cancel);
            file.Finish();
            await using (var written = new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            {
                BackupReader.Read(written);
            }

            var name = store.Keep(file, occasion);
            store.Clear();
            log.Add(LogAction.BackupMade, Severity.Info, actor, name);
            await db.SaveChangesAsync(CancellationToken.None);
            return name;
        }
        catch (Exception ex) when (ex is not OperationCanceledException && ex is not BackupException)
        {
            throw new BackupException(TroubleOf(ex), ex);
        }
    }

    /// <summary>All of it is read at the same moment, whatever people change in the meantime.</summary>
    private async Task WriteAsync(StagedFile file, CancellationToken cancel)
    {
        await using var moment = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancel);
        using var writer = new BackupWriter(file, await installation.HeadAsync(cancel));
        foreach (var id in await installation.ProfilesAsync(cancel))
        {
            writer.Add(await installation.ProfileAsync(id, Limits.VersionsInABackup, cancel));
            if (writer.Length > Limits.Backup)
            {
                throw new BackupException(BackupTrouble.TooLarge);
            }
        }

        writer.Finish();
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
