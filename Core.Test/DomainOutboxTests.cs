using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Core.Application.Common.Interfaces;
using Core.Application.Common.Options;
using Core.Domain.Events;
using Core.Infrastructure.Events;
using Core.Infrastructure.Persistence;
using Core.Test.Infrastructure;
using Xunit;

namespace Core.Test;

/// <summary>
/// The domain event outbox: an event is written with its change, run by the handler registered for its type, retried with backoff
/// when the handler throws, dead-lettered when the attempts are used up, and never run twice by two senders at once.
/// The handler here is a test double (<c>test.recorded</c>); no real event type exists yet. The sender is driven explicitly, never by a timer.
/// </summary>
[Collection("Integration")]
public sealed class DomainOutboxTests(PgContainerFixture pg) : IntegrationTestBase(pg)
{
    private const string TestType = "test.recorded";

    /// <summary>Test double: records every event id it handles and can be told to fail or to be slow.</summary>
    private sealed class RecordingHandler : IOutboxEventHandler
    {
        private int _failuresLeft;
        public RecordingHandler(int failures = 0) => _failuresLeft = failures;

        public string EventType => TestType;
        public List<Guid> Handled { get; } = [];
        public int Calls;
        public TimeSpan Delay { get; init; }

        public async Task HandleAsync(OutboxEvent outboxEvent, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Calls);
            if (Delay > TimeSpan.Zero) await Task.Delay(Delay, cancellationToken);
            if (Interlocked.Decrement(ref _failuresLeft) >= 0) throw new InvalidOperationException("boom");
            lock (Handled) Handled.Add(outboxEvent.Id);
        }
    }

    private DomainOutboxProcessor Processor(RecordingHandler? handler, DomainOutboxOptions? options = null) => new(
        new TestFactory(pg.ConnectionString),
        handler is null ? [] : [handler],
        Options.Create(options ?? new DomainOutboxOptions()),
        NullLogger<DomainOutboxProcessor>.Instance);

    private sealed class TestFactory(string connectionString) : IDbContextFactory<CoreDbContext>
    {
        public CoreDbContext CreateDbContext() =>
            new(new DbContextOptionsBuilder<CoreDbContext>().UseNpgsql(connectionString).Options);
    }

    private async Task<Guid> WriteEventAsync(Guid? workspaceId = null, string type = TestType)
    {
        await using var db = SeedDb();
        var evt = OutboxEvent.Create(type, "Post", Guid.NewGuid(), "{\"postId\":1}", workspaceId, DateTimeOffset.UtcNow);
        db.OutboxEvents.Add(evt);
        await db.SaveChangesAsync();
        return evt.Id;
    }

    private async Task<OutboxEvent> ReloadAsync(Guid id)
    {
        await using var db = SeedDb();
        return await db.OutboxEvents.AsNoTracking().SingleAsync(e => e.Id == id);
    }

    private async Task MakeDueAsync(Guid id)
    {
        await using var db = SeedDb();
        await db.OutboxEvents.Where(e => e.Id == id).ExecuteUpdateAsync(s => s.SetProperty(e => e.NextAttemptAt, DateTimeOffset.UtcNow.AddSeconds(-1)));
    }

    /// <summary>A due event is run by its handler once and marked processed; a global event (no workspace) works the same.</summary>
    [Fact]
    public async Task A_due_event_is_handled_and_marked_processed()
    {
        var handler = new RecordingHandler();
        var workspaceEvent = await WriteEventAsync(Guid.NewGuid());
        var globalEvent = await WriteEventAsync(null);

        var summary = await Processor(handler).ProcessDueAsync();

        Assert.True(summary.Processed >= 2);
        Assert.Contains(workspaceEvent, handler.Handled);
        Assert.Contains(globalEvent, handler.Handled);
        var row = await ReloadAsync(workspaceEvent);
        Assert.NotNull(row.ProcessedAt);
        Assert.Equal(1, row.Attempts);
        Assert.Null(row.LastError);

        // A second run finds nothing more to do for it.
        await Processor(handler).ProcessDueAsync();
        Assert.Equal(1, handler.Handled.Count(id => id == workspaceEvent));
    }

    /// <summary>A failing handler keeps the event with the error and a later due time; once due again it succeeds.</summary>
    [Fact]
    public async Task A_failed_event_is_retried_after_its_backoff()
    {
        var handler = new RecordingHandler(failures: 1);
        var id = await WriteEventAsync();

        await Processor(handler).ProcessDueAsync();

        var failed = await ReloadAsync(id);
        Assert.Null(failed.ProcessedAt);
        Assert.Equal(1, failed.Attempts);
        Assert.Contains("boom", failed.LastError);
        Assert.True(failed.NextAttemptAt > DateTimeOffset.UtcNow.AddSeconds(30));

        // Not due yet: the next run leaves it alone.
        await Processor(handler).ProcessDueAsync();
        Assert.Equal(1, (await ReloadAsync(id)).Attempts);

        await MakeDueAsync(id);
        await Processor(handler).ProcessDueAsync();

        var done = await ReloadAsync(id);
        Assert.NotNull(done.ProcessedAt);
        Assert.Equal(2, done.Attempts);
        Assert.Contains(id, handler.Handled);
    }

    /// <summary>After the maximum attempts the event is dead-lettered: never picked up again, error kept; an unknown type fails the same way.</summary>
    [Fact]
    public async Task Exhausted_attempts_dead_letter_the_event_and_unknown_types_fail_visibly()
    {
        var failing = new RecordingHandler(failures: 100);
        var id = await WriteEventAsync();
        var unknown = await WriteEventAsync(type: "test.nobody-handles-this");
        var options = new DomainOutboxOptions { MaxAttempts = 2 };

        await Processor(failing, options).ProcessDueAsync();
        await MakeDueAsync(id);
        await MakeDueAsync(unknown);
        var last = await Processor(failing, options).ProcessDueAsync();

        Assert.True(last.DeadLettered >= 2);
        var dead = await ReloadAsync(id);
        Assert.Null(dead.ProcessedAt);
        Assert.Equal(2, dead.Attempts);
        Assert.Contains("boom", dead.LastError);
        Assert.Contains("No handler", (await ReloadAsync(unknown)).LastError);

        await MakeDueAsync(id);
        var calls = failing.Calls;
        await Processor(failing, options).ProcessDueAsync();
        Assert.Equal(calls, failing.Calls);
    }

    /// <summary>Two sender instances running at the same moment handle the event exactly once.</summary>
    [Fact]
    public async Task Two_senders_never_handle_the_same_event_twice()
    {
        var handler = new RecordingHandler { Delay = TimeSpan.FromMilliseconds(300) };
        var id = await WriteEventAsync();

        await Task.WhenAll(Processor(handler).ProcessDueAsync(), Processor(handler).ProcessDueAsync());

        Assert.Equal(1, handler.Handled.Count(h => h == id));
        Assert.NotNull((await ReloadAsync(id)).ProcessedAt);
    }

    /// <summary>With the sender switched off the events are kept and nothing runs.</summary>
    [Fact]
    public async Task A_disabled_sender_leaves_events_waiting()
    {
        var handler = new RecordingHandler();
        var id = await WriteEventAsync();

        var summary = await Processor(handler, new DomainOutboxOptions { Enabled = false }).ProcessDueAsync();

        Assert.Equal(0, summary.Due);
        Assert.DoesNotContain(id, handler.Handled);
        Assert.Null((await ReloadAsync(id)).ProcessedAt);
    }

    /// <summary>An event added in the same SaveChanges as its change is rolled back with it: no change saved, no event.</summary>
    [Fact]
    public async Task An_event_exists_only_if_its_change_was_saved()
    {
        var aggregateId = Guid.NewGuid();
        await using (var db = SeedDb())
        {
            db.OutboxEvents.Add(OutboxEvent.Create(TestType, "Post", aggregateId, "{}", null, DateTimeOffset.UtcNow));
            var broken = OutboxEvent.Create(TestType, "Post", aggregateId, "{}", null, DateTimeOffset.UtcNow);
            broken.Type = null!;   // violates the column rules, so the whole SaveChanges fails
            db.OutboxEvents.Add(broken);
            await Assert.ThrowsAnyAsync<Exception>(() => db.SaveChangesAsync());
        }

        await using var check = SeedDb();
        Assert.False(await check.OutboxEvents.AnyAsync(e => e.AggregateId == aggregateId));
    }
}
