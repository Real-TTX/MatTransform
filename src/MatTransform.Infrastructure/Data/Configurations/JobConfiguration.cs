using MatTransform.Core.Jobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatTransform.Infrastructure.Data.Configurations;

internal sealed class JobConfiguration : IEntityTypeConfiguration<Job>
{
    public void Configure(EntityTypeBuilder<Job> b)
    {
        b.ToTable("Job");
        b.Property(x => x.Kind).HasMaxLength(20);
        b.Property(x => x.Lane).HasMaxLength(10);
        b.Property(x => x.Error).HasMaxLength(100);
        b.HasIndex(x => new { x.Lane, x.State, x.RunAt });
        b.HasIndex(x => new { x.Kind, x.Subject }).IsUnique().HasFilter($"\"State\" = {(int)JobState.Waiting}");
    }
}
