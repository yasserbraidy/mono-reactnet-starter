using Core.Application.Common.Interfaces;
using Hangfire;
using System.Linq.Expressions;

namespace Core.Infrastructure.BackgroundJobs;

public sealed class HangfireJobScheduler(IBackgroundJobClient client) : IJobScheduler
{
    /// <summary>Recurring-job ids that older versions registered and that must be removed from Hangfire on sync.
    /// Empty in the starter; a project adds a key here when it retires a job.</summary>
    internal static readonly string[] RetiredKeys = [];

    public void Enqueue(string key, Guid runId)
    {
        var invocation = ResolveManualInvocation(key, runId);
        client.Enqueue(invocation);
    }

    internal static Expression<Func<StarterRecurringJobs, Task>> ResolveManualInvocation(string key, Guid runId) =>
        key switch
        {
            "JobRunLogRetention" => job => job.RunJobRunLogRetentionAsync(runId, CancellationToken.None),
            "SampleHeartbeat" => job => job.RunSampleHeartbeatAsync(runId, CancellationToken.None),
            "WebhookDeliveryDispatch" => job => job.RunWebhookDeliveryDispatchAsync(runId, CancellationToken.None),
            "NotificationOutboxDispatch" => job => job.RunNotificationOutboxDispatchAsync(runId, CancellationToken.None),
            "MfaResetCompletion" => job => job.RunMfaResetCompletionAsync(runId, CancellationToken.None),
            "DomainOutboxDispatch" => job => job.RunDomainOutboxDispatchAsync(runId, CancellationToken.None),
            _ => throw new ArgumentOutOfRangeException(nameof(key))
        };

    internal static Expression<Func<StarterRecurringJobs, Task>> ResolveRecurringInvocation(string key) =>
        key switch
        {
            "JobRunLogRetention" => job => job.RunJobRunLogRetentionAsync(null, CancellationToken.None),
            "SampleHeartbeat" => job => job.RunSampleHeartbeatAsync(null, CancellationToken.None),
            "WebhookDeliveryDispatch" => job => job.RunWebhookDeliveryDispatchAsync(null, CancellationToken.None),
            "NotificationOutboxDispatch" => job => job.RunNotificationOutboxDispatchAsync(null, CancellationToken.None),
            "MfaResetCompletion" => job => job.RunMfaResetCompletionAsync(null, CancellationToken.None),
            "DomainOutboxDispatch" => job => job.RunDomainOutboxDispatchAsync(null, CancellationToken.None),
            _ => throw new ArgumentOutOfRangeException(nameof(key))
        };

    internal static bool IsKnownKey(string key)
    {
        return key is "JobRunLogRetention" or "SampleHeartbeat" or "WebhookDeliveryDispatch" or "NotificationOutboxDispatch" or "MfaResetCompletion" or "DomainOutboxDispatch";
    }
}
