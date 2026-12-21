using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Core.Domain.Notifications;

namespace Core.Infrastructure.Persistence.Configurations;

public sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();

        builder.Property(x => x.Title).IsRequired().HasMaxLength(200);
        builder.Property(x => x.Body).IsRequired().HasMaxLength(2000);
        builder.Property(x => x.Type).IsRequired();
        builder.Property(x => x.Icon).HasMaxLength(500);
        builder.Property(x => x.Link).HasMaxLength(1000);
        builder.Property(x => x.Metadata).HasColumnType("jsonb");
        builder.Property(x => x.Channels).IsRequired();
        builder.Property(x => x.TargetScope).IsRequired();
        builder.Property(x => x.IsDeleted).IsRequired().HasDefaultValue(false);

        builder.HasIndex(x => x.WorkspaceId);
        builder.HasIndex(x => x.CreatedByUserId);
        builder.HasIndex(x => new { x.CreatedByUserId, x.CreatedAt });
        builder.HasIndex(x => x.IsDeleted);
        // Retention sweep scans by age.
        builder.HasIndex(x => x.CreatedAt);

        builder.HasMany(x => x.Recipients)
            .WithOne(x => x.Notification)
            .HasForeignKey(x => x.NotificationId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(x => x.UserNotifications)
            .WithOne(x => x.Notification)
            .HasForeignKey(x => x.NotificationId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
