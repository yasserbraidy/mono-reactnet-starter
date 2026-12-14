using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Core.Domain.Events;

namespace Core.Infrastructure.Persistence.Configurations;

public sealed class OutboxEventConfiguration : IEntityTypeConfiguration<OutboxEvent>
{
    public void Configure(EntityTypeBuilder<OutboxEvent> builder)
    {
        builder.ToTable("OutboxEvents");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.Type).IsRequired().HasMaxLength(100);
        builder.Property(x => x.AggregateType).IsRequired().HasMaxLength(100);
        builder.Property(x => x.Payload).IsRequired().HasColumnType("jsonb");
        builder.Property(x => x.Attempts).IsRequired().HasDefaultValue(0);
        builder.Property(x => x.LastError).HasMaxLength(500);

        // The sender scan: only unprocessed rows matter.
        builder.HasIndex(x => x.NextAttemptAt).HasFilter("\"ProcessedAt\" IS NULL");
        builder.HasIndex(x => new { x.AggregateType, x.AggregateId });
    }
}
