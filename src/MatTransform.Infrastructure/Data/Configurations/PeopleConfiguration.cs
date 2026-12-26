using MatTransform.Core;
using MatTransform.Core.Accounts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatTransform.Infrastructure.Data.Configurations;

internal sealed class RecoveryCodeConfiguration : IEntityTypeConfiguration<RecoveryCode>
{
    public void Configure(EntityTypeBuilder<RecoveryCode> b)
    {
        b.ToTable("RecoveryCode");
        b.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class InvitationConfiguration : IEntityTypeConfiguration<Invitation>
{
    public void Configure(EntityTypeBuilder<Invitation> b)
    {
        b.ToTable("Invitation");
        b.Property(x => x.Email).HasMaxLength(Limits.Email);
        b.Property(x => x.EmailKey).HasMaxLength(Limits.Email);
        b.Property(x => x.Name).HasMaxLength(Limits.PersonName);
        b.HasIndex(x => x.EmailKey).IsUnique();
        b.HasIndex(x => x.TokenHash).IsUnique();
    }
}

internal sealed class AccountLinkConfiguration : IEntityTypeConfiguration<AccountLink>
{
    public void Configure(EntityTypeBuilder<AccountLink> b)
    {
        b.ToTable("AccountLink");
        b.HasIndex(x => x.TokenHash).IsUnique();
        b.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);
    }
}
