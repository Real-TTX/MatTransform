using MatTransform.Core;
using MatTransform.Core.Accounts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatTransform.Infrastructure.Data.Configurations;

internal sealed class AccountConfiguration : IEntityTypeConfiguration<Account>
{
    public void Configure(EntityTypeBuilder<Account> b)
    {
        b.ToTable("Account");
        b.Property(x => x.Email).HasMaxLength(Limits.Email);
        b.Property(x => x.EmailKey).HasMaxLength(Limits.Email);
        b.Property(x => x.Name).HasMaxLength(Limits.PersonName);
        b.Property(x => x.Language).HasMaxLength(2);
        b.Property(x => x.Theme).HasMaxLength(5);
        b.Property(x => x.Version).IsRowVersion();
        b.HasIndex(x => x.EmailKey).IsUnique();
    }
}

internal sealed class AccountSessionConfiguration : IEntityTypeConfiguration<AccountSession>
{
    public void Configure(EntityTypeBuilder<AccountSession> b)
    {
        b.ToTable("AccountSession");
        b.Property(x => x.UserAgent).HasMaxLength(Limits.UserAgent);
        b.HasIndex(x => x.TokenHash).IsUnique();
        b.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);
    }
}
