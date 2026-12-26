using MatTransform.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.People;

/// <summary>Whoever changes who may come in and what for waits for the one before. So two administrators cannot lower each other at the same moment, and an address is not invited twice.</summary>
internal static class PeopleLock
{
    private const int Number = 7131;

    /// <summary>Holds until the transaction ends.</summary>
    public static Task HoldAsync(AppDbContext db, CancellationToken cancel) => db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock({Number})", cancel);
}
