using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Settings;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<AccountTries> Tries => Set<AccountTries>();
    public DbSet<AccountSession> Sessions => Set<AccountSession>();
    public DbSet<Setting> Settings => Set<Setting>();

    /// <summary>Saves, and says so when somebody else has changed the same record in the meantime.</summary>
    /// <exception cref="ConflictException">The version of the form is no longer the one in the database.</exception>
    internal async Task SaveAsync(CancellationToken cancel)
    {
        try
        {
            await SaveChangesAsync(cancel);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConflictException(ex);
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema("public");
        modelBuilder.UseIdentityAlwaysColumns();
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }
}
