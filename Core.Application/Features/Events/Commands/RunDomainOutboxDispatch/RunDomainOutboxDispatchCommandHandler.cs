using MediatR;
using Core.Application.Common;
using Core.Application.Common.Interfaces;
using Core.Domain.Jobs;

namespace Core.Application.Features.Events.Commands.RunDomainOutboxDispatch;

public sealed class RunDomainOutboxDispatchCommandHandler(
    IDomainOutboxProcessor processor,
    IJobExecutionContextAccessor executionContextAccessor) : IRequestHandler<RunDomainOutboxDispatchCommand, Result<int>>
{
    private const string Source = "DomainOutboxDispatch";

    public async Task<Result<int>> Handle(RunDomainOutboxDispatchCommand request, CancellationToken cancellationToken)
    {
        var context = executionContextAccessor.Current;
        var summary = await processor.ProcessDueAsync(cancellationToken);
        context.Log(JobLogLevel.Information,
            $"Handled {summary.Due} due event(s): {summary.Processed} processed, {summary.Retrying} will retry, {summary.DeadLettered} dead-lettered.",
            new { summary.Due, summary.Processed, summary.Retrying, summary.DeadLettered }, source: Source);
        if (summary.DeadLettered > 0)
            context.Log(JobLogLevel.Warning, $"{summary.DeadLettered} event(s) were dead-lettered in this run.", new { summary.DeadLettered }, source: Source);
        context.ReportProgress(summary.Due, summary.Due, $"{summary.Due} due");

        var purged = await processor.PurgeOldAsync(cancellationToken);
        if (purged > 0)
            context.Log(JobLogLevel.Information, $"Purged {purged} old processed events.", new { purged }, source: Source);

        return Result<int>.Success(summary.Due);
    }
}
