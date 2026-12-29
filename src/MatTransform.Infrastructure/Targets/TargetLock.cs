using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Rights;
using MatTransform.Core.Targets;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Targets;

/// <summary>
/// Fields, words and outputs of a target are changed one after the other: whoever comes second finds what the first one has written. So two people change two fields of the same document,
/// and nobody puts back an old state of the rest.
/// </summary>
internal static class TargetLock
{
    /// <summary>Holds the target until the transaction ends.</summary>
    /// <exception cref="NotFoundException">There is no such target.</exception>
    /// <exception cref="ForbiddenException">The actor has lost the right while waiting.</exception>
    public static async Task<Target> HoldAsync(AppDbContext db, Person actor, long id, CancellationToken cancel)
    {
        var target = await db.Targets.FromSql($"""select * from "Target" where "Id" = {id} for update""").SingleOrDefaultAsync(cancel) ?? throw new NotFoundException();
        await StillAllowed.DemandAsync(db, actor, Right.EditProfiles, cancel);
        return target;
    }
}
