using MatTransform.Core;
using MatTransform.Core.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatTransform.Infrastructure.Data.Configurations;

internal sealed class SettingConfiguration : IEntityTypeConfiguration<Setting>
{
    public void Configure(EntityTypeBuilder<Setting> b)
    {
        b.ToTable("Setting", table => table.HasCheckConstraint("CK_Setting_Only", $"\"Id\" = {Setting.Only}"));
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.PublicUrl).HasMaxLength(Limits.Url);
        b.Property(x => x.Mail).HasColumnType("json");
        b.Property(x => x.Version).IsRowVersion();
        b.HasData(new Setting());
    }
}
