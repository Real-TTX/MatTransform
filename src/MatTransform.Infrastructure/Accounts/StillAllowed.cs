using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Accounts;

/// <summary>A request knows the rights of a person from its beginning. Whoever has waited in the middle asks again: the person may have been blocked or lowered since then.</summary>
internal static class StillAllowed
{
    /// <exception cref="ForbiddenException">The person may not do it any more.</exception>
    public static async Task DemandAsync(AppDbContext db, Person person, Right right, CancellationToken cancel)
    {
        var role = await db.Accounts.Where(x => x.Id == person.Id && !x.Disabled).Select(x => (AppRole?)x.Role).SingleOrDefaultAsync(cancel);
        if (role?.Has(right) is not true)
        {
            throw new ForbiddenException();
        }
    }
}
