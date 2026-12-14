namespace Core.Application.Common.Options;

/// <summary>Settings of the domain event outbox (<c>DomainOutbox:*</c>).</summary>
public sealed class DomainOutboxOptions
{
    public const string SectionName = "DomainOutbox";

    /// <summary>When false the sender does nothing (events are still written and wait). Tests drive the processor explicitly.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>Attempts (the first run plus retries) before an event is dead-lettered. Backoff: 1 min, 5 min, 30 min, 2 h, 6 h.</summary>
    public int MaxAttempts { get; init; } = 5;

    public int BatchSize { get; init; } = 100;

    /// <summary>How long a worker holds a claimed event before another worker may take it over.</summary>
    public int ClaimLeaseSeconds { get; init; } = 120;

    /// <summary>Processed events are deleted after this many days; 0 keeps them forever. Dead letters are never purged.</summary>
    public int RetentionDays { get; init; } = 30;
}
