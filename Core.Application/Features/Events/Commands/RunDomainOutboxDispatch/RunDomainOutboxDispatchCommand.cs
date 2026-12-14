using Core.Application.Common.Cqrs;

namespace Core.Application.Features.Events.Commands.RunDomainOutboxDispatch;

/// <summary>Body of the tracked <c>DomainOutboxDispatch</c> job (every minute): runs every due domain event and purges old processed ones. Returns how many were due.</summary>
public sealed record RunDomainOutboxDispatchCommand : ICommand<int>;
