using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Core.Application.Common.Events;
using Core.Application.Common.Interfaces;
using Core.Application.Common.Notifications;
using Core.Application.Common.Options;
using Core.Application.Features.Account.Commands.RegisterPushDevice;
using Core.Domain.Events;
using Core.Domain.Identity;
using Core.Infrastructure.Events;
using Core.Infrastructure.Persistence;
using Core.Test.Infrastructure;
using Xunit;

namespace Core.Test;

/// <summary>
/// A domain event delivered as a push: the outbox runs a <see cref="PushOutboxEventHandler"/>, which sends through the real push delivery
/// service to the devices the user registered. The provider is the capturing fake (no real Firebase call). The event type is a test double.
/// </summary>
[Collection("Integration")]
public sealed class PushOutboxEventTests(PgContainerFixture pg) : IntegrationTestBase(pg)
{
    private const string TestType = "test.push";

    /// <summary>Test double: pushes "Hello" to the user named in the payload.</summary>
    private sealed class TestPushHandler(IPushDeliveryService push) : PushOutboxEventHandler(push)
    {
        public override string EventType => TestType;

        protected override IEnumerable<PushMessage> BuildMessages(OutboxEvent outboxEvent) =>
            [new PushMessage(outboxEvent.AggregateId, "Hello", "A test event happened")];
    }

    private sealed class TestFactory(string connectionString) : IDbContextFactory<CoreDbContext>
    {
        public CoreDbContext CreateDbContext() =>
            new(new DbContextOptionsBuilder<CoreDbContext>().UseNpgsql(connectionString).Options);
    }

    private async Task<User> SeedUserWithDevicesAsync(params string[] tokens)
    {
        var id = Guid.NewGuid();
        var workspace = new Workspace { Id = Guid.NewGuid(), Name = $"ws-{Uid()}" };
        var user = new User
        {
            Id = id, Email = $"po-{Uid()}@test.local", PasswordHash = "x", IsActive = true, LastWorkspaceId = workspace.Id,
            Mfa = new MfaSettings { UserId = id }, Notifications = new NotificationSettings { UserId = id },
        };
        await using (var db = SeedDb())
        {
            db.Workspaces.Add(workspace);
            db.Users.Add(user);
            db.WorkspaceMemberships.Add(new WorkspaceMembership
            {
                Id = Guid.NewGuid(), UserId = id, WorkspaceId = workspace.Id, RoleId = UserRoleId, IsActive = true, JoinedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        foreach (var token in tokens)
        {
            await using var ctx = As(id, user.Email);
            Assert.True((await ctx.Sender.Send(new RegisterPushDeviceCommand(token, "android", null))).IsSuccess);
        }
        return user;
    }

    private async Task<Guid> WriteEventForAsync(User user)
    {
        await using var db = SeedDb();
        var evt = OutboxEvent.Create(TestType, "User", user.Id, "{}", null, DateTimeOffset.UtcNow);
        db.OutboxEvents.Add(evt);
        await db.SaveChangesAsync();
        return evt.Id;
    }

    private DomainOutboxProcessor Processor(TestContext ctx) => new(
        new TestFactory(pg.ConnectionString),
        [new TestPushHandler(ctx.Get<IPushDeliveryService>())],
        Options.Create(new DomainOutboxOptions()),
        NullLogger<DomainOutboxProcessor>.Instance);

    private async Task<OutboxEvent> ReloadAsync(Guid id)
    {
        await using var db = SeedDb();
        return await db.OutboxEvents.AsNoTracking().SingleAsync(e => e.Id == id);
    }

    /// <summary>The event reaches every device of the user, is marked processed, and nobody else is pushed.</summary>
    [Fact]
    public async Task An_event_is_pushed_to_every_device_of_the_user_and_processed()
    {
        var user = await SeedUserWithDevicesAsync($"fcm-{Uid()}-a", $"fcm-{Uid()}-b");
        var other = await SeedUserWithDevicesAsync($"fcm-{Uid()}-c");
        var id = await WriteEventForAsync(user);
        await using var ctx = AsAnon();

        await Processor(ctx).ProcessDueAsync();

        var sender = ctx.Get<CapturingPushNotificationSender>();
        Assert.Equal(2, sender.Attempted.Count);
        Assert.Equal("Hello", sender.LastTitle);
        Assert.NotNull((await ReloadAsync(id)).ProcessedAt);
        await using var db = SeedDb();
        var otherTokens = await db.PushDevices.Where(d => d.UserId == other.Id).Select(d => d.Token).ToListAsync();
        Assert.DoesNotContain(sender.Attempted, t => otherTokens.Contains(t));
    }

    /// <summary>A user with no device is not an error: the event is processed and nothing is sent.</summary>
    [Fact]
    public async Task A_user_without_devices_is_skipped_and_the_event_is_processed()
    {
        var user = await SeedUserWithDevicesAsync();
        var id = await WriteEventForAsync(user);
        await using var ctx = AsAnon();

        await Processor(ctx).ProcessDueAsync();

        Assert.Empty(ctx.Get<CapturingPushNotificationSender>().Attempted);
        Assert.NotNull((await ReloadAsync(id)).ProcessedAt);
    }

    /// <summary>A transient provider failure keeps the event for a retry; a token the provider rejects is pruned and does not block it.</summary>
    [Fact]
    public async Task A_transient_failure_is_retried_and_a_dead_token_is_pruned()
    {
        var dead = $"fcm-{Uid()}-dead";
        var flaky = $"fcm-{Uid()}-flaky";
        var user = await SeedUserWithDevicesAsync(dead, flaky);
        var id = await WriteEventForAsync(user);
        await using var ctx = AsAnon();
        var sender = ctx.Get<CapturingPushNotificationSender>();
        sender.FailWith[dead] = new PushSendException("rejected", isTokenInvalid: true, isTransient: false, 404, "UNREGISTERED");
        sender.FailWith[flaky] = new PushSendException("outage", isTokenInvalid: false, isTransient: true, 503, "UNAVAILABLE");

        await Processor(ctx).ProcessDueAsync();

        var failed = await ReloadAsync(id);
        Assert.Null(failed.ProcessedAt);
        Assert.Equal(1, failed.Attempts);
        Assert.Contains("will be retried", failed.LastError);
        await using (var db = SeedDb())
            Assert.Equal([flaky], await db.PushDevices.Where(d => d.UserId == user.Id).Select(d => d.Token).ToListAsync());

        // The outage is over: the next due run delivers and finishes the event.
        sender.FailWith.Clear();
        await using (var db = SeedDb())
            await db.OutboxEvents.Where(e => e.Id == id).ExecuteUpdateAsync(s => s.SetProperty(e => e.NextAttemptAt, DateTimeOffset.UtcNow.AddSeconds(-1)));
        await Processor(ctx).ProcessDueAsync();

        Assert.NotNull((await ReloadAsync(id)).ProcessedAt);
        Assert.Equal(flaky, sender.LastDeviceToken);
    }
}
