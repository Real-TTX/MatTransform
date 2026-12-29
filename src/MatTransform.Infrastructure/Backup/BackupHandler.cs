using MatTransform.Core;
using MatTransform.Core.Jobs;
using MatTransform.Core.Log;
using MatTransform.Core.Mail;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Jobs;
using MatTransform.Infrastructure.Log;
using MatTransform.Infrastructure.Mail;
using MatTransform.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Backup;

/// <summary>
/// The backup of the night. There is always one job that waits for the next one, and it is as good as any other when its time has passed: an app that was off at three makes up for it when it
/// starts.
/// </summary>
internal sealed class BackupHandler(AppDbContext db, BackupMaker maker, JobQueue jobs, LogWriter log, MailQueue mails, FixedSettings settings, TimeProvider clock) : IJobHandler
{
    public const string Name = "backup";

    /// <summary>The hour on the wall.</summary>
    public const int Hour = 3;

    /// <summary>There is only one backup to wait for.</summary>
    private const long Nightly = 1;

    /// <summary>A disk may have room again an hour later.</summary>
    private const int Tries = 4;
    private static readonly TimeSpan Pause = TimeSpan.FromHours(1);

    public string Kind => Name;

    public string Lane => Name;

    public async Task RunAsync(Job job, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (job.Lost > 1) // the program has died twice on it, and a third time helps nobody
        {
            throw new BackupException(BackupTrouble.Stopped);
        }

        await maker.MakeAsync(BackupOccasion.Nightly, null, cancel);
        await AddNextAsync(CancellationToken.None);
    }

    public async Task<TimeSpan?> FailAsync(Job job, Exception error)
    {
        ArgumentNullException.ThrowIfNull(job);
        var trouble = (error as BackupException)?.Trouble ?? BackupTrouble.Other;
        var isNews = job.Error is null; // the tries after it are not worth another mail
        job.Error = trouble.ToString();
        if (isNews)
        {
            log.Add(LogAction.BackupFailed, Severity.Error, null, job.Error);
            foreach (var account in (await db.Accounts.AsNoTracking().Where(x => !x.Disabled).ToListAsync()).Where(account => account.Role.Has(Right.Manage)))
            {
                await mails.AddNoteAsync(MailKind.BackupFailed, new Recipient(account.Email, account.Name, account.Language), CancellationToken.None, TextCatalog.Get(account.Language, "BackupTrouble." + trouble));
            }
        }

        if (job.Attempt < Tries)
        {
            return Pause;
        }

        AddNext();
        return null;
    }

    /// <summary>Sees to it that a backup is waiting for the next night. One that is being made at this moment plans the next one itself, and when it fails it comes back in an hour.</summary>
    public async Task PlanAsync(CancellationToken cancel)
    {
        if (!await db.Jobs.AnyAsync(x => x.Kind == Name && x.State == JobState.Running, cancel))
        {
            await AddNextAsync(cancel);
        }
    }

    private async Task AddNextAsync(CancellationToken cancel)
    {
        if (!await db.Jobs.AnyAsync(x => x.Kind == Name && x.State == JobState.Waiting, cancel))
        {
            AddNext();
            await db.SaveChangesAsync(cancel);
        }
    }

    private void AddNext() => jobs.AddAt(NextNight(), Name, Name, Nightly);

    /// <summary>The next time that a clock shows three, in UTC. In the night in which the clocks jump over that hour it is the first moment after it.</summary>
    private DateTime NextNight()
    {
        var (now, zone) = (settings.Now(clock), TimeZoneInfo.FindSystemTimeZoneById(settings.TimeZone));
        var at = now.Date.AddHours(Hour);
        at = at > now ? at : at.AddDays(1);
        while (zone.IsInvalidTime(at))
        {
            at = at.AddMinutes(30);
        }

        return TimeZoneInfo.ConvertTimeToUtc(at, zone);
    }
}
