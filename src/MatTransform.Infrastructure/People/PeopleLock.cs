using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.People;

/// <summary>Whoever changes who may come in and what for waits for the one before. So two administrators cannot lower each other at the same moment, and an address is not invited twice.</summary>
internal static class PeopleLock
{
    private const int Number = 7131;

    /// <summary>Holds until the transaction ends.</summary>
    public static Task HoldAsync(AppDbContext db, CancellationToken cancel) => db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock({Number})", cancel);

    /// <summary>The same for an administrator. As nobody changes the own account here, there is always one left afterwards: the one who does it.</summary>
    /// <exception cref="ForbiddenException">Whoever was before has blocked or lowered the actor.</exception>
    public static async Task HoldAsync(AppDbContext db, Person actor, CancellationToken cancel)
    {
        await HoldAsync(db, cancel);
        await StillAllowed.DemandAsync(db, actor, Right.Manage, cancel);
    }
}
