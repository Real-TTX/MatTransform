using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Profiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatTransform.Infrastructure.Data.Configurations;

internal sealed class DraftConfiguration : IEntityTypeConfiguration<ProfileDraft>
{
    private const string ForNewSupplier = "\"ProfileId\" is null";

    public void Configure(EntityTypeBuilder<ProfileDraft> b)
    {
        b.ToTable("ProfileDraft", table => table.HasCheckConstraint("CK_ProfileDraft_Owner", "\"ProfileId\" is not null or \"DeliveryId\" is not null")); // so nobody deletes the list and forgets the draft
        b.Property(x => x.Name).HasMaxLength(Limits.Name);
        b.Property(x => x.NameKey).HasMaxLength(Limits.Name);
        b.HasIndex(x => x.NameKey).IsUnique().HasFilter(ForNewSupplier);
        b.Property(x => x.Content).AsDocument();
        b.HasIndex(x => x.DeliveryId).IsUnique().HasFilter(ForNewSupplier);
        b.HasIndex(x => new { x.ProfileId, x.AccountId }).IsUnique(); // everybody has one of their own
        b.HasOne<Delivery>().WithMany().HasForeignKey(x => x.DeliveryId).OnDelete(DeleteBehavior.SetNull);
        b.HasOne<SupplierProfile>().WithMany().HasForeignKey(x => x.ProfileId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<ProfileVersion>().WithMany().HasForeignKey(x => x.BaseVersionId).OnDelete(DeleteBehavior.SetNull);
        b.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.SetNull);
    }
}
