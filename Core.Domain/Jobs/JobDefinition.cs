using Core.Domain.Common;

namespace Core.Domain.Jobs;

public sealed class JobDefinition : Entity
{
    /// <summary>Generic retention sweep: deletes each job's old per-run logs.</summary>
    public static readonly Guid JobRunLogRetentionId = Guid.Parse("00000000-0000-0000-0000-000000001903");

    /// <summary>Harmless sample job that writes a few log lines and progress, so the Jobs page has run logs to show.</summary>
    public static readonly Guid SampleHeartbeatId = Guid.Parse("00000000-0000-0000-0000-000000001920");

    /// <summary>Delivers due outbound webhook deliveries (first attempts that missed their immediate job, and every retry) and purges old ones.</summary>
    public static readonly Guid WebhookDeliveryDispatchId = Guid.Parse("00000000-0000-0000-0000-000000001930");

    /// <summary>Sends due notification-outbox messages (WhatsApp: first attempts that missed their immediate job, and every retry), dead-letters exhausted ones and purges old ones.</summary>
    public static readonly Guid NotificationOutboxDispatchId = Guid.Parse("00000000-0000-0000-0000-000000001940");

    /// <summary>Applies the self-service MFA resets (Plan.md Phase 8) whose delay has passed and that were not cancelled; idempotent, claims each request first.</summary>
    public static readonly Guid MfaResetCompletionId = Guid.Parse("00000000-0000-0000-0000-000000001950");

    /// <summary>Runs due domain events (OutboxEvents) through their registered handlers, retries with backoff, and purges old processed ones.</summary>
    public static readonly Guid DomainOutboxDispatchId = Guid.Parse("00000000-0000-0000-0000-000000001960");

    public string Key { get; set; } = null!;
    public string Name { get; set; } = null!;
    public string Description { get; set; } = null!;
    public string CronExpression { get; set; } = null!;
    public string TimeZoneId { get; set; } = "UTC";
    public bool IsEnabled { get; set; } = true;
    public int LogRetentionDays { get; set; } = 45;
    public int MaxLogLinesPerRun { get; set; } = 20_000;
}
