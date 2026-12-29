using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Profiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatTransform.Infrastructure.Data.Configurations;

internal sealed class DeliveryConfiguration : IEntityTypeConfiguration<Delivery>
{
    public void Configure(EntityTypeBuilder<Delivery> b)
    {
        b.ToTable("Delivery");
        b.Property(x => x.FileName).HasMaxLength(Limits.FileName);
        b.Property(x => x.Sha256).HasMaxLength(64).IsFixedLength();
        b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20); // the numbers belong to the engine
        b.Property(x => x.Reason).AsDocument();
        b.Property(x => x.Found).AsDocument();
        b.Property(x => x.ReadColumns).AsDocument();
        b.Property(x => x.Answers).AsDocument();
        b.Property(x => x.Supplier).HasMaxLength(Limits.Name);
        b.Property(x => x.PersonName).HasMaxLength(Limits.PersonName);
        b.Property(x => x.Version).IsRowVersion();
        b.HasIndex(x => x.State);
        b.HasIndex(x => x.Sha256);
        b.HasIndex(x => x.CreateDate);
        b.HasIndex(x => x.Import);
        b.HasIndex(x => new { x.ProfileId, x.Id });
        b.HasOne<SupplierProfile>().WithMany().HasForeignKey(x => x.ProfileId).OnDelete(DeleteBehavior.SetNull);
        b.HasOne<DeliveryRun>().WithMany().HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.SetNull);
        b.HasOne<DeliveryRun>().WithMany().HasForeignKey(x => x.WrittenRunId).OnDelete(DeleteBehavior.SetNull);
        b.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.SetNull);
    }
}
