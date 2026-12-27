using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Profiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatTransform.Infrastructure.Data.Configurations;

internal sealed class DraftConfiguration : IEntityTypeConfiguration<ProfileDraft>
{
    public void Configure(EntityTypeBuilder<ProfileDraft> b)
    {
        b.ToTable("ProfileDraft");
        b.Property(x => x.Name).HasMaxLength(Limits.Name);
        b.Property(x => x.NameKey).HasMaxLength(Limits.Name);
        b.HasIndex(x => x.NameKey).IsUnique();
        b.Property(x => x.Content).AsDocument();
        b.HasIndex(x => x.DeliveryId).IsUnique();
        b.HasOne<Delivery>().WithMany().HasForeignKey(x => x.DeliveryId).OnDelete(DeleteBehavior.Restrict); // so nobody deletes the list and forgets the draft
        b.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.SetNull);
    }
}
