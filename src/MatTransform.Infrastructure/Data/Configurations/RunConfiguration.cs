using MatTransform.Core;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatTransform.Infrastructure.Data.Configurations;

internal sealed class RunConfiguration : IEntityTypeConfiguration<DeliveryRun>
{
    public void Configure(EntityTypeBuilder<DeliveryRun> b)
    {
        b.ToTable("DeliveryRun");
        b.Property(x => x.AppVersion).HasMaxLength(100);
        b.Property(x => x.Findings).AsDocument();
        b.Property(x => x.Rules).AsDocument();
        b.Property(x => x.Reasons).AsDocument();
        b.Property(x => x.Sample).AsDocument();
        b.Property(x => x.Held).AsDocument();
        b.Property(x => x.Order).AsDocument();
        b.Property(x => x.Input).AsDocument();
        b.Property(x => x.Seen).HasMaxLength(100);
        b.Property(x => x.Basis).HasMaxLength(100);
        b.Property(x => x.Prices).HasMaxLength(16);
        b.Property(x => x.Levels).AsDocument();
        b.Property(x => x.Articles).AsDocument();
        b.Property(x => x.Supplier).HasMaxLength(Limits.Name);
        b.Ignore(x => x.IsBlocked);
        b.HasOne<Delivery>().WithMany().HasForeignKey(x => x.DeliveryId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<ProfileVersion>().WithMany().HasForeignKey(x => x.VersionId).OnDelete(DeleteBehavior.SetNull);
    }
}

internal sealed class OutputFileConfiguration : IEntityTypeConfiguration<OutputFile>
{
    public void Configure(EntityTypeBuilder<OutputFile> b)
    {
        b.ToTable("OutputFile");
        b.Property(x => x.OutputKey).HasMaxLength(Keys.Longest);
        b.Property(x => x.Name).HasMaxLength(Limits.Name);
        b.Property(x => x.FileName).HasMaxLength(Limits.FileName);
        b.Property(x => x.StoredAs).HasMaxLength(Keys.Longest);
        b.Property(x => x.Sha256).HasMaxLength(64).IsFixedLength();
        b.Property(x => x.ChangedCharacters).HasMaxLength(Limits.Word);
        b.HasOne<DeliveryRun>().WithMany().HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.Cascade);
    }
}
