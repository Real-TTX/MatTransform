using MatTransform.Core;
using MatTransform.Core.Documents;
using MatTransform.Core.Rules;
using MatTransform.Core.Targets;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatTransform.Infrastructure.Data.Configurations;

internal sealed class TargetConfiguration : IEntityTypeConfiguration<Target>
{
    public void Configure(EntityTypeBuilder<Target> b)
    {
        b.ToTable("Target");
        b.Property(x => x.Key).HasMaxLength(Keys.Longest);
        b.Property(x => x.Name).HasMaxLength(Limits.Name);
        b.Property(x => x.TechnicalName).HasMaxLength(Limits.Name);
        b.Property(x => x.Description).HasMaxLength(Limits.Description);
        b.Property(x => x.Fields).AsDocument();
        b.Property(x => x.Words).AsDocument();
        b.HasIndex(x => x.Key).IsUnique();
        b.HasIndex(x => x.NameKey).IsUnique();
    }
}

internal sealed class TargetOutputConfiguration : IEntityTypeConfiguration<TargetOutput>
{
    public void Configure(EntityTypeBuilder<TargetOutput> b)
    {
        b.ToTable("TargetOutput");
        b.Property(x => x.Key).HasMaxLength(Keys.Longest);
        b.Property(x => x.Name).HasMaxLength(Limits.Name);
        b.Property(x => x.Description).HasMaxLength(Limits.Description);
        b.Property(x => x.Content).AsDocument();
        b.HasIndex(x => x.Key).IsUnique();
        b.HasIndex(x => new { x.TargetId, x.NameKey }).IsUnique();
        b.HasOne<Target>().WithMany().HasForeignKey(x => x.TargetId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class SavedRuleConfiguration : IEntityTypeConfiguration<SavedRule>
{
    public void Configure(EntityTypeBuilder<SavedRule> b)
    {
        b.ToTable("SavedRule");
        b.Property(x => x.Key).HasMaxLength(Keys.Longest);
        b.Property(x => x.Name).HasMaxLength(Limits.Name);
        b.Property(x => x.Description).HasMaxLength(Limits.Description);
        b.Property(x => x.Content).AsDocument();
        b.Property(x => x.Version).IsRowVersion();
        b.HasIndex(x => x.Key).IsUnique();
        b.HasIndex(x => x.NameKey).IsUnique();
        b.HasOne<Target>().WithMany().HasForeignKey(x => x.TargetId).OnDelete(DeleteBehavior.Restrict);
    }
}
