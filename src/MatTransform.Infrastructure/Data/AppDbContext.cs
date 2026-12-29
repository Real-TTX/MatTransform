using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Jobs;
using MatTransform.Core.Log;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Core.Settings;
using MatTransform.Core.Targets;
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
    public DbSet<Target> Targets => Set<Target>();
    public DbSet<TargetOutput> Outputs => Set<TargetOutput>();
    public DbSet<SavedRule> Rules => Set<SavedRule>();
    public DbSet<Delivery> Deliveries => Set<Delivery>();
    public DbSet<DeliveryRun> Runs => Set<DeliveryRun>();
    public DbSet<OutputFile> Files => Set<OutputFile>();
    public DbSet<PastList> PastLists => Set<PastList>();
    public DbSet<ProfileDraft> Drafts => Set<ProfileDraft>();
    public DbSet<SupplierProfile> Profiles => Set<SupplierProfile>();
    public DbSet<ProfileVersion> Versions => Set<ProfileVersion>();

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
    internal Task SaveEmailAsync(CancellationToken cancel) => SaveUniqueAsync("Rule.EmailTaken", "Email", cancel);

    /// <summary>Saves something with a new name, which somebody else may have taken at the same moment.</summary>
    /// <exception cref="RuleException">There is something with this name.</exception>
    internal Task SaveNameAsync(CancellationToken cancel) => SaveUniqueAsync("Rule.NameTaken", "Name", cancel);

    /// <summary>Saves a profile, whose supplier somebody else may have taken at the same moment.</summary>
    /// <exception cref="RuleException">There is a profile for this supplier.</exception>
    internal Task SaveSupplierAsync(CancellationToken cancel) => SaveUniqueAsync("Rule.SupplierTaken", "Name", cancel);

    internal static bool IsDuplicate(Exception? ex) => ex is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    /// <summary>Whether what a new row belongs to is no longer there.</summary>
    internal static bool IsGone(Exception? ex) => ex is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation };

    private async Task SaveUniqueAsync(string taken, string field, CancellationToken cancel)
    {
        try
        {
            await SaveAsync(cancel);
        }
        catch (DbUpdateException ex) when (IsDuplicate(ex.InnerException))
        {
            throw new RuleException(taken, field);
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
