using MediatR;
using Core.Application.Common;
using Core.Application.Common.Interfaces;
using Core.Application.Common.Interfaces.Repositories;
using Core.Domain.Media;

namespace Core.Application.Features.Media.Commands.MarkMediaUploaded;

public sealed class MarkMediaUploadedCommandHandler(
    ICallerContextService callerContextService,
    IMediaStorage storage,
    IMediaAssetRepository repository) : IRequestHandler<MarkMediaUploadedCommand, Result<MediaStatusDto>>
{
    public async Task<Result<MediaStatusDto>> Handle(MarkMediaUploadedCommand request, CancellationToken cancellationToken)
    {
        var callerResult = await callerContextService.GetAsync(cancellationToken);
        if (!callerResult.IsSuccess)
            return Result<MediaStatusDto>.Failure(callerResult.Error);

        // An asset of another workspace and an asset of another member are both "not found": nothing tells them apart.
        var asset = await repository.GetOwnedAsync(request.Id, callerResult.Value!.WorkspaceId, callerResult.Value.UserId, cancellationToken);
        if (asset is null)
            return Result<MediaStatusDto>.Failure(Error.NotFound("Media.NotFound", "Media not found."));

        if (asset.Status != MediaStatus.Pending)
            return Result<MediaStatusDto>.Success(ToDto(asset));

        var stored = await storage.HeadAsync(asset.ObjectKey, cancellationToken);
        if (stored is null)
            return Result<MediaStatusDto>.Failure(Error.Conflict("Media.NotUploaded", "The file has not been uploaded yet."));

        if (stored.SizeBytes != asset.SizeBytes || !string.Equals(stored.ContentType, asset.MimeType, StringComparison.OrdinalIgnoreCase))
        {
            asset.Status = MediaStatus.Failed;
            asset.FailureReason = "The uploaded file does not match what was declared (size or type).";
            await storage.DeleteObjectAsync(asset.ObjectKey, cancellationToken);
            await repository.SaveChangesAsync(cancellationToken);
            return Result<MediaStatusDto>.Failure(Error.Validation("Media.Rejected", asset.FailureReason));
        }

        asset.Status = MediaStatus.Uploaded;
        await repository.SaveChangesAsync(cancellationToken);
        return Result<MediaStatusDto>.Success(ToDto(asset));
    }

    private static MediaStatusDto ToDto(MediaAsset a) => new(a.Id, a.Kind, a.Status, a.FailureReason, a.ReadyAt);
}
