using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Common;
using MatTransform.Core.Log;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Log;

/// <summary>A line as it is read.</summary>
/// <param name="Who">The name; nobody means MatTransform itself.</param>
/// <param name="Email">It tells apart two people with the same name, or somebody who has taken the name of somebody else.</param>
public sealed record LogLine(DateTime At, Severity Level, string Text, string? Who, string? Email);

/// <summary>Reads the log, newest first.</summary>
public sealed class LogService(AppDbContext db)
{
    public async Task<PageOf<LogLine>> ListAsync(Person actor, LogFilter filter, int page, CancellationToken cancel = default)
    {
        var lines = Lines(actor, filter);
        var total = await lines.CountAsync(cancel);
        page = PageOf<LogLine>.Nearest(page, Limits.LogLinesAPage, total);
        var rows = await lines.Skip((page - 1) * Limits.LogLinesAPage).Take(Limits.LogLinesAPage).ToListAsync(cancel);
        return new PageOf<LogLine>([.. rows.Select(row => Read(row, actor.Language))], page, Limits.LogLinesAPage, total);
    }

    /// <summary>All lines as a table for a spreadsheet, one after the other: the log may be long.</summary>
    /// <param name="zone">The clock of the pages.</param>
    public async Task WriteCsvAsync(Person actor, LogFilter filter, TimeZoneInfo zone, Stream target, CancellationToken cancel = default)
    {
        var lines = Lines(actor, filter); // whoever may not read it does not get a beginning either
        await using var writer = LogFile.Open(target);
        var file = new LogFile(writer, actor.Language, zone, cancel);
        await file.WriteHeadAsync();
        await foreach (var line in lines.AsAsyncEnumerable().WithCancellation(cancel))
        {
            await file.WriteAsync(Read(line, actor.Language));
        }
    }

    private IQueryable<LogEntry> Lines(Person actor, LogFilter filter)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.Manage);
        var lines = filter switch
        {
            LogFilter.Problems => db.Log.Where(x => x.Level != Severity.Info),
            LogFilter.People => db.Log.Where(x => x.ActorName != null),
            _ => db.Log,
        };
        return lines.AsNoTracking().OrderByDescending(x => x.CreateDate).ThenByDescending(x => x.Id);
    }

    private static LogLine Read(LogEntry entry, string language) => new(entry.CreateDate, entry.Level, LogSentence.Of(entry.Action, entry.Values, language), entry.ActorName, entry.ActorEmail);
}
