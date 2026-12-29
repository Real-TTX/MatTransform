using MatTransform.Core.Common;
using MatTransform.Infrastructure.Accounts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace MatTransform.Infrastructure.Data;

/// <summary>Writes into every row that is saved when and by whom it was made or changed.</summary>
public sealed class AuditInterceptor(CurrentAccount current, TimeProvider clock) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Apply(eventData);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Apply(eventData);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void Apply(DbContextEventData data)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var user = current.Id ?? 0;
        foreach (var entry in data.Context?.ChangeTracker.Entries<AuditableEntity>() ?? [])
        {
            if (entry.State == EntityState.Added)
            {
                (entry.Entity.CreateDate, entry.Entity.CreateUserId) = (now, user);
            }

            if (entry.State is EntityState.Added or EntityState.Modified)
            {
                (entry.Entity.UpdateDate, entry.Entity.UpdateUserId) = (now, user);
            }
        }
    }
}
