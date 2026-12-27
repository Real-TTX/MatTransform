using System.Text.Json;
using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Log;
using MatTransform.Core.Profiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatTransform.Infrastructure.Data.Configurations;

internal sealed class LogEntryConfiguration : IEntityTypeConfiguration<LogEntry>
{
    private static readonly JsonSerializerOptions Json = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public void Configure(EntityTypeBuilder<LogEntry> b)
    {
        b.ToTable("LogEntry");
        b.Property(x => x.Action).HasConversion<string>().HasMaxLength(60);
        b.Property(x => x.ActorName).HasMaxLength(Limits.PersonName);
        b.Property(x => x.ActorEmail).HasMaxLength(Limits.Email);
        b.Property(x => x.Values).HasColumnType("json").HasConversion(
            values => JsonSerializer.Serialize(values, Json),
            text => JsonSerializer.Deserialize<List<string>>(text, Json) ?? new List<string>(),
            new ValueComparer<IReadOnlyList<string>>((a, z) => a!.SequenceEqual(z!), values => values.Count, values => values)); // a line is never changed
        b.HasIndex(x => x.CreateDate);
        b.HasIndex(x => new { x.DeliveryId, x.Id });
        b.HasIndex(x => new { x.ProfileId, x.Id });
        b.HasOne<SupplierProfile>().WithMany().HasForeignKey(x => x.ProfileId).OnDelete(DeleteBehavior.SetNull);
        b.HasOne<Delivery>().WithMany().HasForeignKey(x => x.DeliveryId).OnDelete(DeleteBehavior.SetNull);
        b.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.SetNull);
    }
}
