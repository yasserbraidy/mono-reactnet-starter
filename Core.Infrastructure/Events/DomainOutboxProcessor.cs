using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Core.Application.Common.Interfaces;
using Core.Application.Common.Options;
using Core.Infrastructure.Persistence;

namespace Core.Infrastructure.Events;

/// <summary>
/// Runs the domain event outbox. Each event is claimed first with one atomic update that pushes <c>NextAttemptAt</c> forward by the
/// lease, so two senders (two instances, or an overlapping run) never run the same event together; the event of a crashed worker becomes due
/// again when its lease ends. A failed attempt keeps the event with the next attempt after 1 min, 5 min, 30 min, 2 h, 6 h; the last allowed
/// attempt leaves it unprocessed with its error (dead letter). An event with no registered handler fails the same way, so it stays visible.
/// </summary>
public sealed class DomainOutboxProcessor(
    IDbContextFactory<CoreDbContext> dbFactory,
    IEnumerable<IOutboxEventHandler> handlers,
    IOptions<DomainOutboxOptions> options,
    ILogger<DomainOutboxProcessor> logger) : IDomainOutboxProcessor
{
    internal static readonly TimeSpan[] Backoff =
        [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30), TimeSpan.FromHours(2), TimeSpan.FromHours(6)];

    private enum Outcome { NotClaimed, Processed, Retrying, DeadLettered }

    public async Task<DomainOutboxSummary> ProcessDueAsync(CancellationToken cancellationToken = default)
    {
        var settings = options.Value;
        if (!settings.Enabled) return new DomainOutboxSummary(0, 0, 0, 0, 0);

        var maxAttempts = Math.Max(1, settings.MaxAttempts);
        List<Guid> due;
        await using (var db = await dbFactory.CreateDbContextAsync(cancellationToken))
        {
            var now = DateTimeOffset.UtcNow;
            due = await db.OutboxEvents.AsNoTracking()
                .Where(e => e.ProcessedAt == null && e.Attempts < maxAttempts && e.NextAttemptAt <= now)
                .OrderBy(e => e.NextAttemptAt)
                .Select(e => e.Id)
                .Take(Math.Max(1, settings.BatchSize))
                .ToListAsync(cancellationToken);
        }

        int processed = 0, retrying = 0, dead = 0, notClaimed = 0;
        foreach (var id in due)
        {
            switch (await RunOneAsync(id, maxAttempts, settings, cancellationToken))
            {
                case Outcome.Processed: processed++; break;
                case Outcome.Retrying: retrying++; break;
                case Outcome.DeadLettered: dead++; break;
                default: notClaimed++; break;
            }
        }
        return new DomainOutboxSummary(due.Count, processed, retrying, dead, notClaimed);
    }

    public async Task<int> PurgeOldAsync(CancellationToken cancellationToken = default)
    {
        var days = options.Value.RetentionDays;
        if (days <= 0) return 0;
        var cutoff = DateTimeOffset.UtcNow.AddDays(-days);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.OutboxEvents.Where(e => e.ProcessedAt != null && e.ProcessedAt < cutoff).ExecuteDeleteAsync(cancellationToken);
    }

    private async Task<Outcome> RunOneAsync(Guid id, int maxAttempts, DomainOutboxOptions settings, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var lease = now.AddSeconds(Math.Max(10, settings.ClaimLeaseSeconds));

        var claimed = await db.OutboxEvents
            .Where(e => e.Id == id && e.ProcessedAt == null && e.Attempts < maxAttempts && e.NextAttemptAt <= now)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.NextAttemptAt, lease), cancellationToken);
        if (claimed == 0) return Outcome.NotClaimed;

        var evt = await db.OutboxEvents.SingleAsync(e => e.Id == id, cancellationToken);
        string? error = null;
        try
        {
            var handler = handlers.FirstOrDefault(h => string.Equals(h.EventType, evt.Type, StringComparison.Ordinal));
            if (handler is null) error = $"No handler is registered for event type '{evt.Type}'.";
            else await handler.HandleAsync(evt, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Type and message only: never the payload, never the exception object.
            error = Truncate($"{ex.GetType().Name}: {ex.Message}", 500);
        }

        evt.Attempts++;
        if (error is null)
        {
            evt.ProcessedAt = now;
            evt.LastError = null;
            await db.SaveChangesAsync(cancellationToken);
            return Outcome.Processed;
        }

        evt.LastError = error;
        evt.NextAttemptAt = now + Backoff[Math.Min(evt.Attempts - 1, Backoff.Length - 1)];
        await db.SaveChangesAsync(cancellationToken);
        if (evt.Attempts < maxAttempts) return Outcome.Retrying;

        logger.LogWarning("Outbox event {EventId} ({EventType}) dead-lettered after {Attempts} attempt(s)", evt.Id, evt.Type, evt.Attempts);
        return Outcome.DeadLettered;
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
