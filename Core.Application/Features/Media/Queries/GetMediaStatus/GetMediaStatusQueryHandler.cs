using MediatR;
using Core.Application.Common;
using Core.Application.Common.Interfaces;
using Core.Application.Common.Interfaces.Repositories;

namespace Core.Application.Features.Media.Queries.GetMediaStatus;

public sealed class GetMediaStatusQueryHandler(
    ICallerContextService callerContextService,
    IMediaAssetRepository repository) : IRequestHandler<GetMediaStatusQuery, Result<MediaStatusDto>>
{
    public async Task<Result<MediaStatusDto>> Handle(GetMediaStatusQuery request, CancellationToken cancellationToken)
    {
        var callerResult = await callerContextService.GetAsync(cancellationToken);
        if (!callerResult.IsSuccess)
            return Result<MediaStatusDto>.Failure(callerResult.Error);

        var asset = await repository.GetOwnedAsync(request.Id, callerResult.Value!.WorkspaceId, callerResult.Value.UserId, cancellationToken);
        return asset is null
            ? Result<MediaStatusDto>.Failure(Error.NotFound("Media.NotFound", "Media not found."))
            : Result<MediaStatusDto>.Success(new MediaStatusDto(asset.Id, asset.Kind, asset.Status, asset.FailureReason, asset.ReadyAt));
    }
}
