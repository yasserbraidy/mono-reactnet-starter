using Core.Application.Features.Events.Commands.RunDomainOutboxDispatch;
using Core.Application.Features.Auth.Commands.RunMfaResetCompletion;
using Core.Application.Features.Jobs.Commands.RunJobRunLogRetention;
using Core.Application.Features.Jobs.Commands.RunSampleHeartbeat;
using Core.Application.Features.Notifications.Commands.RunNotificationOutboxDispatch;
using Core.Application.Features.Webhooks.Commands.RunWebhookDeliveryDispatch;
using Core.Domain.Jobs;
using MediatR;

namespace Core.Infrastructure.BackgroundJobs;

/// <summary>
/// The Hangfire entry points of the starter's jobs. An inheriting app adds its own class for its domain jobs.
/// Each method wraps a MediatR command in <see cref="IJobRunner"/>, which records the run, its logs and its
/// progress. A project adds its own jobs here, plus one case in <see cref="HangfireJobScheduler"/> and a seeded
/// <see cref="JobDefinition"/> row.
/// </summary>
public sealed class StarterRecurringJobs(IJobRunner runner, ISender sender)
{
    public Task RunJobRunLogRetentionAsync(Guid? runId = null, CancellationToken cancellationToken = default) =>
        runner.ExecuteAsync(JobDefinition.JobRunLogRetentionId, async ct =>
        {
            var result = await sender.Send(new RunJobRunLogRetentionCommand(), ct);
            if (!result.IsSuccess) throw new InvalidOperationException(result.Error.Message);
        }, runId, cancellationToken);

    public Task RunSampleHeartbeatAsync(Guid? runId = null, CancellationToken cancellationToken = default) =>
        runner.ExecuteAsync(JobDefinition.SampleHeartbeatId, async ct =>
        {
            var result = await sender.Send(new RunSampleHeartbeatCommand(), ct);
            if (!result.IsSuccess) throw new InvalidOperationException(result.Error.Message);
        }, runId, cancellationToken);

    public Task RunNotificationOutboxDispatchAsync(Guid? runId = null, CancellationToken cancellationToken = default) =>
        runner.ExecuteAsync(JobDefinition.NotificationOutboxDispatchId, async ct =>
        {
            var result = await sender.Send(new RunNotificationOutboxDispatchCommand(), ct);
            if (!result.IsSuccess) throw new InvalidOperationException(result.Error.Message);
        }, runId, cancellationToken);

    public Task RunMfaResetCompletionAsync(Guid? runId = null, CancellationToken cancellationToken = default) =>
        runner.ExecuteAsync(JobDefinition.MfaResetCompletionId, async ct =>
        {
            var result = await sender.Send(new RunMfaResetCompletionCommand(), ct);
            if (!result.IsSuccess) throw new InvalidOperationException(result.Error.Message);
        }, runId, cancellationToken);

    public Task RunWebhookDeliveryDispatchAsync(Guid? runId = null, CancellationToken cancellationToken = default) =>
        runner.ExecuteAsync(JobDefinition.WebhookDeliveryDispatchId, async ct =>
        {
            var result = await sender.Send(new RunWebhookDeliveryDispatchCommand(), ct);
            if (!result.IsSuccess) throw new InvalidOperationException(result.Error.Message);
        }, runId, cancellationToken);

    public Task RunDomainOutboxDispatchAsync(Guid? runId = null, CancellationToken cancellationToken = default) =>
        runner.ExecuteAsync(JobDefinition.DomainOutboxDispatchId, async ct =>
        {
            var result = await sender.Send(new RunDomainOutboxDispatchCommand(), ct);
            if (!result.IsSuccess) throw new InvalidOperationException(result.Error.Message);
        }, runId, cancellationToken);
}
