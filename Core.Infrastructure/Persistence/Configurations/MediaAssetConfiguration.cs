using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Core.Domain.Identity;
using Core.Domain.Media;

namespace Core.Infrastructure.Persistence.Configurations;

public sealed class MediaAssetConfiguration : IEntityTypeConfiguration<MediaAsset>
{
    public void Configure(EntityTypeBuilder<MediaAsset> builder)
    {
        builder.ToTable("MediaAssets");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();

        builder.HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.OwnerUserId).OnDelete(DeleteBehavior.Cascade);

        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(x => x.ObjectKey).IsRequired().HasMaxLength(300);
        builder.Property(x => x.ThumbnailKey).HasMaxLength(300);
        builder.Property(x => x.MimeType).IsRequired().HasMaxLength(100);
        builder.Property(x => x.MultipartUploadId).HasMaxLength(500);
        builder.Property(x => x.AttemptCount).IsRequired().HasDefaultValue(0);
        builder.Property(x => x.FailureReason).HasMaxLength(500);

        builder.HasIndex(x => x.WorkspaceId);
        builder.HasIndex(x => new { x.OwnerUserId, x.CreatedAt });
        // The cleanup of abandoned uploads (a later slice) scans Pending rows by age.
        builder.HasIndex(x => x.CreatedAt).HasFilter("\"Status\" = 'Pending'");
    }
}
