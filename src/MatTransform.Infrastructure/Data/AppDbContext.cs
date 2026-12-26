using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Jobs;
using MatTransform.Core.Log;
using MatTransform.Core.Settings;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MatTransform.Infrastructure.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<AccountTries> Tries => Set<AccountTries>();
    public DbSet<AccountSession> Sessions => Set<AccountSession>();
    public DbSet<RecoveryCode> RecoveryCodes => Set<RecoveryCode>();
    public DbSet<Invitation> Invitations => Set<Invitation>();
    public DbSet<AccountLink> Links => Set<AccountLink>();
    public DbSet<Setting> Settings => Set<Setting>();
    public DbSet<Job> Jobs => Set<Job>();
    public DbSet<LogEntry> Log => Set<LogEntry>();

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

    /// <summary>Saves an account with a new address, which somebody else may have taken at the same moment.</summary>
    /// <exception cref="RuleException">There is an account with this address.</exception>
    internal async Task SaveEmailAsync(CancellationToken cancel)
    {
        try
        {
            await SaveAsync(cancel);
        }
        catch (DbUpdateException ex) when (IsDuplicate(ex.InnerException))
        {
            throw new RuleException("Rule.EmailTaken", "Email");
        }
    }

    internal static bool IsDuplicate(Exception? ex) => ex is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    /// <summary>Whether what a new row belongs to is no longer there.</summary>
    internal static bool IsGone(Exception? ex) => ex is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation };

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema("public");
        modelBuilder.UseIdentityAlwaysColumns();
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }
}
