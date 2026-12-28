using MatTransform.Core.Deliveries;
using MatTransform.Core.Profiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatTransform.Infrastructure.Data.Configurations;

internal sealed class PastListConfiguration : IEntityTypeConfiguration<PastList>
{
    public void Configure(EntityTypeBuilder<PastList> b)
    {
        b.ToTable("PastList");
        b.Property(x => x.Sha256).HasMaxLength(64).IsFixedLength();
        b.Property(x => x.Prices).HasMaxLength(16);
        b.HasIndex(x => new { x.ProfileId, x.Sha256 }).IsUnique();
        b.HasOne<SupplierProfile>().WithMany().HasForeignKey(x => x.ProfileId).OnDelete(DeleteBehavior.Cascade);
    }
}
