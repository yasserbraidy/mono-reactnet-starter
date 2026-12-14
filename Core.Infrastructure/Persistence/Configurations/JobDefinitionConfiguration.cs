using Core.Domain.Jobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Core.Infrastructure.Persistence.Configurations;

public sealed class JobDefinitionConfiguration : IEntityTypeConfiguration<JobDefinition>
{
    public void Configure(EntityTypeBuilder<JobDefinition> builder)
    {
        builder.ToTable("JobDefinitions");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.Key).IsRequired().HasMaxLength(100);
        builder.HasIndex(x => x.Key).IsUnique();
        builder.Property(x => x.Name).IsRequired().HasMaxLength(200);
        builder.Property(x => x.Description).IsRequired().HasMaxLength(500);
        builder.Property(x => x.CronExpression).IsRequired().HasMaxLength(100);
        builder.Property(x => x.TimeZoneId).IsRequired().HasMaxLength(100);
        builder.Property(x => x.IsEnabled).IsRequired().HasDefaultValue(true);
        builder.Property(x => x.LogRetentionDays).IsRequired().HasDefaultValue(45);
        builder.Property(x => x.MaxLogLinesPerRun).IsRequired().HasDefaultValue(20000);
        builder.HasData(
            new JobDefinition
            {
                Id = JobDefinition.JobRunLogRetentionId,
                Key = "JobRunLogRetention",
                Name = "Job log retention",
                Description = "Delete old per-run job logs based on each job's retention policy",
                CronExpression = "0 2 * * *",
                TimeZoneId = "UTC",
                IsEnabled = true,
                LogRetentionDays = 45,
                MaxLogLinesPerRun = 20000
            },
            new JobDefinition
            {
                Id = JobDefinition.SampleHeartbeatId,
                Key = "SampleHeartbeat",
                Name = "Sample heartbeat",
                Description = "Harmless sample job: writes a few log lines and progress steps so run logs can be inspected",
                CronExpression = "0 * * * *",
                TimeZoneId = "UTC",
                IsEnabled = true,
                LogRetentionDays = 45,
                MaxLogLinesPerRun = 20000
            },
            new JobDefinition
            {
                Id = JobDefinition.WebhookDeliveryDispatchId,
                Key = "WebhookDeliveryDispatch",
                Name = "Webhook delivery dispatch",
                Description = "Send outbound webhook deliveries that are due (retries with backoff) and purge old delivery records",
                CronExpression = "* * * * *",
                TimeZoneId = "UTC",
                IsEnabled = true,
                LogRetentionDays = 7,
                MaxLogLinesPerRun = 5000
            },
            new JobDefinition
            {
                Id = JobDefinition.NotificationOutboxDispatchId,
                Key = "NotificationOutboxDispatch",
                Name = "Notification outbox dispatch",
                Description = "Send WhatsApp notification messages that are due (retries with backoff), dead-letter exhausted ones and purge old outbox rows",
                CronExpression = "* * * * *",
                TimeZoneId = "UTC",
                IsEnabled = true,
                LogRetentionDays = 7,
                MaxLogLinesPerRun = 5000
            },
            new JobDefinition
            {
                Id = JobDefinition.MfaResetCompletionId,
                Key = "MfaResetCompletion",
                Name = "MFA reset completion",
                Description = "Apply self-service MFA resets whose waiting period has passed and that were not cancelled (clears every MFA method and recovery code, signs every session out) and purge old finished requests",
                CronExpression = "* * * * *",
                TimeZoneId = "UTC",
                IsEnabled = true,
                LogRetentionDays = 30,
                MaxLogLinesPerRun = 5000
            },
            new JobDefinition
            {
                Id = JobDefinition.DomainOutboxDispatchId,
                Key = "DomainOutboxDispatch",
                Name = "Domain outbox dispatch",
                Description = "Run due domain events through their registered handlers, retry failures with backoff, dead-letter exhausted ones and purge old processed events",
                CronExpression = "* * * * *",
                TimeZoneId = "UTC",
                IsEnabled = true,
                LogRetentionDays = 30,
                MaxLogLinesPerRun = 5000
            });
    }
}
