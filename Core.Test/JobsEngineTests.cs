using System.Text.Json;
using Core.Application.Common.Interfaces;
using Core.Application.Common.Interfaces.Repositories;
using Core.Application.Features.Jobs.Commands.RunJobRunLogRetention;
using Core.Application.Features.Jobs.Commands.TriggerJob;
using Core.Application.Features.Jobs.Commands.UpdateJobSchedule;
using Core.Application.Features.Jobs.Queries.DescribeCron;
using Core.Application.Features.Jobs.Queries.ExportJobRunLogs;
using Core.Application.Features.Jobs.Queries.GetJob;
using Core.Application.Features.Jobs.Queries.GetJobRun;
using Core.Application.Features.Jobs.Queries.GetJobRunLogs;
using Core.Application.Features.Jobs.Queries.GetJobRuns;
using Core.Application.Features.Jobs.Queries.GetJobs;
using Core.Domain.Identity;
using Core.Domain.Jobs;
using Core.Infrastructure.BackgroundJobs;
using Core.Test.Infrastructure;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Core.Test;

/// <summary>
/// Integration tests for the background jobs engine and the Jobs API handlers: run tracking, run logs
/// (ordering, paging, cap, export), retention, manual trigger, schedule update, cron description, the
/// platform-admin gate and the Hangfire schedule synchronizer. Hangfire itself is not started: the scheduler and
/// the synchronizer are test doubles (see <see cref="IntegrationTestBase"/>).
/// </summary>
[Collection("Integration")]
public sealed class JobsEngineTests(PgContainerFixture pg) : IntegrationTestBase(pg)
{
    private const string SampleKey = "SampleHeartbeat";
    private const string RetentionKey = "JobRunLogRetention";

    /// <summary>The two sample jobs are seeded with their stable ids, keys and default schedules.</summary>
    [Fact]
    public async Task Sample_job_definitions_are_seeded_with_stable_ids()
    {
        await using var db = SeedDb();
        var retention = await db.JobDefinitions.SingleAsync(d => d.Key == RetentionKey);
        var sample = await db.JobDefinitions.SingleAsync(d => d.Key == SampleKey);

        Assert.Equal(JobDefinition.JobRunLogRetentionId, retention.Id);
        Assert.Equal("0 2 * * *", retention.CronExpression);
        Assert.Equal(JobDefinition.SampleHeartbeatId, sample.Id);
        Assert.Equal("0 * * * *", sample.CronExpression);
    }

    /// <summary>The executor records a succeeded run and a failed run (and rethrows the failure).</summary>
    [Fact]
    public async Task Tracked_job_records_success_and_failure()
    {
        await using var ctx = AsAnon();
        var runner = ctx.Get<IJobRunner>();
        await runner.ExecuteAsync(JobDefinition.SampleHeartbeatId, _ => Task.CompletedTask);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            runner.ExecuteAsync(JobDefinition.SampleHeartbeatId, _ => throw new InvalidOperationException("test failure")));
        await using var db = SeedDb();
        Assert.True(await db.JobRuns.AnyAsync(r => r.JobDefinitionId == JobDefinition.SampleHeartbeatId && r.Status == JobRunStatus.Succeeded));
        Assert.True(await db.JobRuns.AnyAsync(r => r.JobDefinitionId == JobDefinition.SampleHeartbeatId && r.Status == JobRunStatus.Failed));
    }

    /// <summary>The sample job writes its log lines and progress through the job execution context.</summary>
    [Fact]
    public async Task Sample_heartbeat_job_writes_logs_and_progress()
    {
        await using var ctx = AsAnon();
        await ctx.Get<StarterRecurringJobs>().RunSampleHeartbeatAsync();

        await using var db = SeedDb();
        var run = await db.JobRuns
            .Where(r => r.JobDefinitionId == JobDefinition.SampleHeartbeatId)
            .OrderByDescending(r => r.ScheduledAt)
            .FirstAsync();
        Assert.Equal(JobRunStatus.Succeeded, run.Status);
        Assert.Equal(100, run.ProgressPercent);
        var messages = await db.JobRunLogs.Where(l => l.JobRunId == run.Id).OrderBy(l => l.Sequence).Select(l => l.Message).ToListAsync();
        Assert.Contains("Heartbeat started.", messages);
        Assert.Contains("Heartbeat step 5 of 5.", messages);
        Assert.Contains("Heartbeat finished.", messages);
    }

    /// <summary>The queries require a platform admin, and run history is paged on the server.</summary>
    [Fact]
    public async Task Jobs_queries_require_platform_admin_and_page_history_on_server()
    {
        var admin = await SeedActorAsync(platformAdmin: false);
        await using (var forbidden = As(admin.Id, admin.Email!))
        {
            Assert.False((await forbidden.Sender.Send(new GetJobsQuery())).IsSuccess);
            Assert.False((await forbidden.Sender.Send(new GetJobRunsQuery(SampleKey))).IsSuccess);
        }

        var platformAdmin = await SeedActorAsync(platformAdmin: true);
        var from = new DateTimeOffset(2031, 1, 1, 0, 0, 0, TimeSpan.Zero);
        await using (var db = SeedDb())
        {
            for (var i = 0; i < 5; i++)
                db.JobRuns.Add(new JobRun { Id = Guid.NewGuid(), JobDefinitionId = JobDefinition.SampleHeartbeatId,
                    Status = i < 3 ? JobRunStatus.Succeeded : JobRunStatus.Failed, ScheduledAt = from.AddDays(i) });
            await db.SaveChangesAsync();
        }

        await using var ctx = As(platformAdmin.Id, platformAdmin.Email!);
        var summaries = await ctx.Sender.Send(new GetJobsQuery(from, from.AddDays(5)));
        Assert.True(summaries.IsSuccess, summaries.Error.Message);
        var summary = Assert.Single(summaries.Value!, j => j.Key == SampleKey);
        Assert.Equal(5, summary.TotalRuns);
        Assert.Equal(3, summary.SucceededRuns);
        Assert.Equal(2, summary.FailedRuns);
        Assert.NotNull(summary.LatestRun);

        var first = await ctx.Sender.Send(new GetJobRunsQuery(SampleKey, 1, 2, null, from, from.AddDays(5)));
        var second = await ctx.Sender.Send(new GetJobRunsQuery(SampleKey, 2, 2, null, from, from.AddDays(5)));
        Assert.True(first.IsSuccess, first.Error.Message);
        Assert.True(second.IsSuccess, second.Error.Message);
        Assert.Equal(5, first.Value!.TotalCount);
        Assert.Equal(2, first.Value.Items.Count);
        Assert.Equal(2, second.Value!.Items.Count);
        Assert.Empty(first.Value.Items.Select(x => x.Id).Intersect(second.Value.Items.Select(x => x.Id)));
        Assert.False((await ctx.Sender.Send(new GetJobRunsQuery("unknown"))).IsSuccess);
        Assert.False((await ctx.Sender.Send(new GetJobRunsQuery(SampleKey, 1, 201))).IsSuccess);
    }

    /// <summary>A manual trigger stores the requester on a Scheduled run and queues the selected job.</summary>
    [Fact]
    public async Task Manual_trigger_records_requester_and_queues_selected_job()
    {
        var user = await SeedActorAsync(platformAdmin: true);
        await using var ctx = As(user.Id, user.Email!);
        var scheduler = new CapturingScheduler();
        var handler = new TriggerJobCommandHandler(ctx.Get<ICallerContextService>(), ctx.Get<IJobRepository>(),
            scheduler, NullLogger<TriggerJobCommandHandler>.Instance);
        var result = await handler.Handle(new TriggerJobCommand(SampleKey), CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error.Message);
        Assert.NotNull(result.Value);
        Assert.Equal(result.Value!.RunId, scheduler.RunId);
        Assert.Equal(SampleKey, scheduler.Key);
        await using var db = SeedDb();
        var run = await db.JobRuns.SingleAsync(r => r.Id == result.Value.RunId);
        Assert.Equal(user.Id, run.TriggeredBy);
        Assert.Equal(JobRunStatus.Scheduled, run.Status);
    }

    /// <summary>Schedule updates validate cron, zone and retention, re-sync Hangfire, and a disabled job can still be triggered.</summary>
    [Fact]
    public async Task Schedule_update_and_describe_work_and_allow_manual_trigger_while_disabled()
    {
        var platformAdmin = await SeedActorAsync(platformAdmin: true);
        await using var ctx = As(platformAdmin.Id, platformAdmin.Email!);
        try
        {
            var invalid = await ctx.Sender.Send(new UpdateJobScheduleCommand(SampleKey, "bad cron", "UTC", true, 45, 20000));
            Assert.False(invalid.IsSuccess);
            Assert.Equal("Jobs.InvalidCron", invalid.Error.Code);

            var update = await ctx.Sender.Send(new UpdateJobScheduleCommand(SampleKey, "0 0 9 1 * *", "Asia/Beirut", false, 30, 15000));
            Assert.True(update.IsSuccess, update.Error.Message);
            Assert.Equal("Asia/Beirut", update.Value!.TimeZoneId);
            Assert.False(update.Value.IsEnabled);
            Assert.Empty(update.Value.NextOccurrences);
            Assert.Equal(1, ((TestJobScheduleSynchronizer)ctx.Get<IJobScheduleSynchronizer>()).SyncCount);
            var tooFrequent = await ctx.Sender.Send(new UpdateJobScheduleCommand(SampleKey, "*/30 * * * * *", "UTC", true, 45, 20000));
            Assert.Equal("Jobs.CronTooFrequent", tooFrequent.Error.Code);
            var badZone = await ctx.Sender.Send(new UpdateJobScheduleCommand(SampleKey, "0 9 * * *", "Bad/Zone", true, 45, 20000));
            Assert.Equal("Jobs.InvalidTimeZone", badZone.Error.Code);
            var badRetention = await ctx.Sender.Send(new UpdateJobScheduleCommand(SampleKey, "0 9 * * *", "UTC", true, 0, 20000));
            Assert.Equal("Jobs.InvalidRetention", badRetention.Error.Code);

            var trigger = await ctx.Sender.Send(new TriggerJobCommand(SampleKey));
            Assert.True(trigger.IsSuccess, trigger.Error.Message);
            Assert.NotNull(trigger.Value);
            await using var db = SeedDb();
            var run = await db.JobRuns.SingleAsync(r => r.Id == trigger.Value!.RunId);
            Assert.Equal(JobRunStatus.Scheduled, run.Status);
        }
        finally
        {
            await using var db = SeedDb();
            var definition = await db.JobDefinitions.SingleAsync(d => d.Id == JobDefinition.SampleHeartbeatId);
            definition.CronExpression = "0 * * * *";
            definition.TimeZoneId = "UTC";
            definition.IsEnabled = true;
            definition.LogRetentionDays = 45;
            definition.MaxLogLinesPerRun = 20000;
            await db.SaveChangesAsync();
        }
    }

    /// <summary>An invalid cron expression is returned as data (IsValid = false), not as an error.</summary>
    [Fact]
    public async Task Describe_cron_returns_invalid_as_data()
    {
        var platformAdmin = await SeedActorAsync(platformAdmin: true);
        await using var ctx = As(platformAdmin.Id, platformAdmin.Email!);

        var invalid = await ctx.Sender.Send(new DescribeCronQuery("not-a-cron", "UTC"));
        Assert.True(invalid.IsSuccess);
        Assert.False(invalid.Value!.IsValid);
        Assert.Empty(invalid.Value.NextOccurrences);

        var valid5 = await ctx.Sender.Send(new DescribeCronQuery("0 9 * * *", "UTC"));
        Assert.True(valid5.IsSuccess);
        Assert.True(valid5.Value!.IsValid);
        Assert.NotEmpty(valid5.Value.NextOccurrences);

        var valid6 = await ctx.Sender.Send(new DescribeCronQuery("0 0 9 1 * *", "Asia/Beirut"));
        Assert.True(valid6.IsSuccess);
        Assert.True(valid6.Value!.IsValid);
        Assert.NotEmpty(valid6.Value.NextOccurrences);
        Assert.Contains("09:00 AM", valid6.Value.Description);
    }

    /// <summary>Every Jobs query and command refuses a caller who is not a platform admin.</summary>
    [Fact]
    public async Task Jobs_endpoints_are_handler_gated_to_platform_admin()
    {
        var admin = await SeedActorAsync(platformAdmin: false);
        await using var forbidden = As(admin.Id, admin.Email!);

        Assert.False((await forbidden.Sender.Send(new GetJobQuery(SampleKey))).IsSuccess);
        Assert.False((await forbidden.Sender.Send(new DescribeCronQuery("0 0 * * *", "UTC"))).IsSuccess);
        Assert.False((await forbidden.Sender.Send(new GetJobRunQuery(Guid.NewGuid()))).IsSuccess);
        Assert.False((await forbidden.Sender.Send(new GetJobRunLogsQuery(Guid.NewGuid()))).IsSuccess);
        Assert.False((await forbidden.Sender.Send(new ExportJobRunLogsQuery(Guid.NewGuid()))).IsSuccess);
        Assert.False((await forbidden.Sender.Send(new GetJobsQuery())).IsSuccess);
        Assert.False((await forbidden.Sender.Send(new GetJobRunsQuery(SampleKey))).IsSuccess);
        Assert.False((await forbidden.Sender.Send(new TriggerJobCommand(SampleKey))).IsSuccess);
        var denied = await forbidden.Sender.Send(new UpdateJobScheduleCommand(SampleKey, "0 0 * * *", "UTC", true, 45, 20000));
        Assert.Equal("Jobs.SuperAdminOnly", denied.Error.Code);
    }

    /// <summary>Cron validation covers frequency, time zone, DST-correct occurrences and the extended syntax.</summary>
    [Fact]
    public async Task Cron_validates_frequency_zone_and_dst_occurrences()
    {
        await using var ctx = AsAnon();
        var service = ctx.Get<IJobCronService>();
        var winter = service.Describe("0 0 9 1 * *", "Asia/Beirut", new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var summer = service.Describe("0 0 9 1 * *", "Asia/Beirut", new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero));
        Assert.True(winter.IsValid);
        Assert.True(summer.IsValid);
        Assert.Equal(new DateTimeOffset(2026, 1, 1, 7, 0, 0, TimeSpan.Zero), winter.NextOccurrences[0]);
        Assert.Equal(new DateTimeOffset(2026, 6, 1, 6, 0, 0, TimeSpan.Zero), summer.NextOccurrences[0]);
        Assert.Equal("Jobs.CronTooFrequent", service.Describe("*/30 * * * * *", "UTC", DateTimeOffset.UtcNow).ErrorCode);
        Assert.Equal("Jobs.InvalidTimeZone", service.Describe("0 9 * * *", "Bad/Zone", DateTimeOffset.UtcNow).ErrorCode);
        Assert.True(service.Describe("0 9 * * MON-FRI", "UTC", DateTimeOffset.UtcNow).IsValid);
        Assert.True(service.Describe("0 9 L * ?", "UTC", DateTimeOffset.UtcNow).IsValid);
        Assert.True(service.Describe("0 9 15W * ?", "UTC", DateTimeOffset.UtcNow).IsValid);
        Assert.True(service.Describe("0 9 ? * MON#2", "UTC", DateTimeOffset.UtcNow).IsValid);
    }

    /// <summary>Logs are sequenced, cursor-paged and exportable, and a failed run keeps its error log and progress.</summary>
    [Fact]
    public async Task Job_logs_are_ordered_cursor_paged_and_survive_failure_with_progress()
    {
        var definitionId = Guid.NewGuid();
        var key = $"test-{Uid()}";
        await using (var seed = SeedDb())
        {
            seed.JobDefinitions.Add(new JobDefinition
            {
                Id = definitionId, Key = key, Name = key, Description = key, CronExpression = "0 0 * * *",
                MaxLogLinesPerRun = 1000
            });
            await seed.SaveChangesAsync();
        }
        await using var ctx = AsAnon();
        var runner = ctx.Get<IJobRunner>();
        await runner.ExecuteAsync(definitionId, _ =>
        {
            var execution = ctx.Get<IJobExecutionContextAccessor>().Current;
            execution.ReportProgress(2, 2, "two processed");
            for (var i = 0; i < 10; i++) execution.Log(JobLogLevel.Debug, $"line {i}", new { i });
            return Task.CompletedTask;
        });
        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.ExecuteAsync(definitionId, _ =>
        {
            ctx.Get<IJobExecutionContextAccessor>().Current.Log(JobLogLevel.Information, "before failure");
            throw new InvalidOperationException("failure detail");
        }));
        await using var db = SeedDb();
        var completed = await db.JobRuns.SingleAsync(r => r.JobDefinitionId == definitionId && r.Status == JobRunStatus.Succeeded);
        var failed = await db.JobRuns.SingleAsync(r => r.JobDefinitionId == definitionId && r.Status == JobRunStatus.Failed);
        Assert.Equal(100, completed.ProgressPercent);
        Assert.Equal(2, completed.ProcessedItems);
        Assert.Equal(2, completed.TotalItems);
        Assert.Contains("failure detail", (await db.JobRunLogs.SingleAsync(l => l.JobRunId == failed.Id && l.Level == JobLogLevel.Error)).Exception);
        var all = await db.JobRunLogs.Where(l => l.JobRunId == completed.Id).OrderBy(l => l.Sequence).Select(l => l.Sequence).ToListAsync();
        Assert.Equal(Enumerable.Range(1, all.Count).Select(i => (long)i), all);
        var reader = await SeedActorAsync(platformAdmin: true);
        await using var readerCtx = As(reader.Id, reader.Email!);
        var first = await readerCtx.Sender.Send(new GetJobRunLogsQuery(completed.Id, 0, 4));
        var second = await readerCtx.Sender.Send(new GetJobRunLogsQuery(completed.Id, first.Value!.LastSequence, 4));
        Assert.True(first.IsSuccess, first.Error.Message);
        Assert.True(second.IsSuccess, second.Error.Message);
        Assert.True(first.Value.HasMore);
        Assert.Empty(first.Value.Items.Select(i => i.Sequence).Intersect(second.Value!.Items.Select(i => i.Sequence)));
        var detail = await readerCtx.Sender.Send(new GetJobQuery(key));
        Assert.True(detail.IsSuccess, detail.Error.Message);
        Assert.NotNull(detail.Value!.AverageDurationMs);
        var filtered = await readerCtx.Sender.Send(new GetJobRunsQuery(key, Status: JobRunStatus.Failed));
        Assert.True(filtered.IsSuccess, filtered.Error.Message);
        Assert.Single(filtered.Value!.Items);
        var exported = await readerCtx.Sender.Send(new ExportJobRunLogsQuery(failed.Id));
        Assert.True(exported.IsSuccess, exported.Error.Message);
        Assert.Contains("failure detail", exported.Value!.Content);
    }

    /// <summary>A run stops recording at the per-run line cap and writes exactly one truncation warning.</summary>
    [Fact]
    public async Task Job_log_truncation_writes_one_warning_at_cap()
    {
        var definitionId = Guid.NewGuid();
        await using (var seed = SeedDb())
        {
            seed.JobDefinitions.Add(new JobDefinition
            {
                Id = definitionId, Key = $"test-{Uid()}", Name = "Cap test", Description = "Cap test", CronExpression = "0 0 * * *",
                MaxLogLinesPerRun = 3
            });
            await seed.SaveChangesAsync();
        }
        await using (var ctx = AsAnon())
        {
            await ctx.Get<IJobRunner>().ExecuteAsync(definitionId, _ =>
            {
                for (var i = 0; i < 20; i++) ctx.Get<IJobExecutionContextAccessor>().Current.Log(JobLogLevel.Debug, $"line {i}");
                return Task.CompletedTask;
            });
        }
        await using var db = SeedDb();
        var run = await db.JobRuns.SingleAsync(r => r.JobDefinitionId == definitionId);
        var logs = await db.JobRunLogs.Where(l => l.JobRunId == run.Id).OrderBy(l => l.Sequence).ToListAsync();
        Assert.Equal(4, run.LogCount);
        Assert.Equal(4, logs.Count);
        Assert.Single(logs, l => l.Level == JobLogLevel.Warning && l.Message == "Log truncated after 3 lines.");
    }

    /// <summary>The retention job deletes logs older than each definition's own retention window and keeps newer ones.</summary>
    [Fact]
    public async Task Job_log_retention_respects_each_definition_cutoff()
    {
        var fastId = Guid.NewGuid();
        var slowId = Guid.NewGuid();
        var fastRunId = Guid.NewGuid();
        var slowRunId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        await using (var db = SeedDb())
        {
            db.JobDefinitions.AddRange(
                new JobDefinition { Id = fastId, Key = $"fast-{Uid()}", Name = "Fast", Description = "Fast", CronExpression = "0 0 * * *", LogRetentionDays = 5 },
                new JobDefinition { Id = slowId, Key = $"slow-{Uid()}", Name = "Slow", Description = "Slow", CronExpression = "0 0 * * *", LogRetentionDays = 20 });
            db.JobRuns.AddRange(
                new JobRun { Id = fastRunId, JobDefinitionId = fastId, ScheduledAt = now },
                new JobRun { Id = slowRunId, JobDefinitionId = slowId, ScheduledAt = now });
            db.JobRunLogs.AddRange(
                new JobRunLog { Id = Guid.NewGuid(), JobRunId = fastRunId, Sequence = 1, Timestamp = now.AddDays(-10), Level = JobLogLevel.Information, Message = "old-fast" },
                new JobRunLog { Id = Guid.NewGuid(), JobRunId = fastRunId, Sequence = 2, Timestamp = now.AddDays(-1), Level = JobLogLevel.Information, Message = "new-fast" },
                new JobRunLog { Id = Guid.NewGuid(), JobRunId = slowRunId, Sequence = 1, Timestamp = now.AddDays(-25), Level = JobLogLevel.Information, Message = "old-slow" },
                new JobRunLog { Id = Guid.NewGuid(), JobRunId = slowRunId, Sequence = 2, Timestamp = now.AddDays(-10), Level = JobLogLevel.Information, Message = "new-slow" });
            await db.SaveChangesAsync();
        }
        await using (var ctx = AsAnon())
        {
            var result = await ctx.Sender.Send(new RunJobRunLogRetentionCommand());
            Assert.True(result.IsSuccess, result.Error.Message);
            Assert.True(result.Value >= 2);
        }
        await using var check = SeedDb();
        Assert.Equal(new[] { "new-fast" }, await check.JobRunLogs.Where(l => l.JobRunId == fastRunId).Select(l => l.Message).ToArrayAsync());
        Assert.Equal(new[] { "new-slow" }, await check.JobRunLogs.Where(l => l.JobRunId == slowRunId).Select(l => l.Message).ToArrayAsync());
    }

    /// <summary>The synchronizer schedules a Hangfire recurring job for every enabled, known definition.</summary>
    [Fact]
    public async Task Schedule_sync_schedules_known_enabled_definitions()
    {
        await using var ctx = AsAnon();
        var recurring = new CapturingRecurringJobManager();
        var synchronizer = new JobScheduleSynchronizer(
            recurring, ctx.Get<IJobRepository>(), NullLogger<JobScheduleSynchronizer>.Instance);

        await synchronizer.SyncAsync();

        Assert.Empty(recurring.Removed);
        var scheduled = recurring.AddedOrUpdated.Select(a => a.Key).ToArray();
        Assert.Contains(RetentionKey, scheduled);
        Assert.Contains(SampleKey, scheduled);
        Assert.Contains("WebhookDeliveryDispatch", scheduled);
        Assert.Contains("NotificationOutboxDispatch", scheduled);
        Assert.Contains("MfaResetCompletion", scheduled);
        Assert.Contains("DomainOutboxDispatch", scheduled);
        // Definitions seeded by other tests have no Hangfire entry point and are skipped, never scheduled.
        Assert.All(scheduled, key => Assert.True(key is RetentionKey or SampleKey or "WebhookDeliveryDispatch" or "NotificationOutboxDispatch" or "MfaResetCompletion" or "DomainOutboxDispatch", $"Unexpected recurring job '{key}'."));
    }

    private sealed class CapturingScheduler : IJobScheduler
    {
        public string? Key { get; private set; }
        public Guid RunId { get; private set; }
        public void Enqueue(string key, Guid runId) { Key = key; RunId = runId; }
    }

    private sealed class CapturingRecurringJobManager : IRecurringJobManager
    {
        public List<string> Removed { get; } = [];
        public List<(string Key, string Cron)> AddedOrUpdated { get; } = [];

        public void AddOrUpdate(string recurringJobId, Hangfire.Common.Job job, string cronExpression, RecurringJobOptions options) =>
            AddedOrUpdated.Add((recurringJobId, cronExpression));

        public void Trigger(string recurringJobId) { }

        public void RemoveIfExists(string recurringJobId) => Removed.Add(recurringJobId);
    }

    /// <summary>A user for the Jobs tests: a platform admin, or a plain workspace Admin who is not one.</summary>
    private async Task<User> SeedActorAsync(bool platformAdmin)
    {
        var userId = Guid.NewGuid();
        var actor = new User
        {
            Id = userId, Email = $"jobs-{Uid()}@test.local", PasswordHash = "x",
            IsPlatformAdmin = platformAdmin, IsActive = true, EmailVerified = true,
            Mfa = new MfaSettings { UserId = userId }, Notifications = new NotificationSettings { UserId = userId }
        };
        await using var db = SeedDb();
        db.Users.Add(actor);
        await db.SaveChangesAsync();
        return actor;
    }
}
