using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Targets;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatTransform.Infrastructure.Data.Configurations;

internal sealed class ProfileConfiguration : IEntityTypeConfiguration<SupplierProfile>
{
    public void Configure(EntityTypeBuilder<SupplierProfile> b)
    {
        b.ToTable("SupplierProfile");
        b.Property(x => x.Key).HasMaxLength(Keys.Longest);
        b.Property(x => x.Name).HasMaxLength(Limits.Name);
        b.Property(x => x.NameKey).HasMaxLength(Limits.Name);
        b.Property(x => x.Description).HasMaxLength(Limits.Description);
        b.Property(x => x.FileStem).HasMaxLength(Limits.Word);
        b.Property(x => x.KnownColumns).AsDocument();
        b.HasIndex(x => x.Key).IsUnique();
        b.HasIndex(x => x.NameKey).IsUnique();
        b.HasOne<Target>().WithMany().HasForeignKey(x => x.TargetId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ProfileVersion>().WithMany().HasForeignKey(x => x.CurrentVersionId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class VersionConfiguration : IEntityTypeConfiguration<ProfileVersion>
{
    public void Configure(EntityTypeBuilder<ProfileVersion> b)
    {
        b.ToTable("ProfileVersion");
        b.Property(x => x.Content).AsDocument();
        b.Property(x => x.Title).AsDocument();
        b.Property(x => x.AuthorName).HasMaxLength(Limits.PersonName);
        b.HasIndex(x => new { x.ProfileId, x.Number }).IsUnique();
        b.HasIndex(x => x.DraftId);
        b.HasOne<SupplierProfile>().WithMany().HasForeignKey(x => x.ProfileId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Delivery>().WithMany().HasForeignKey(x => x.DeliveryId).OnDelete(DeleteBehavior.SetNull);
        b.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.SetNull);
    }
}
