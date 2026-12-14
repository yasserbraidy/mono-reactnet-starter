using MediatR;
using Microsoft.Extensions.Options;
using Core.Application.Common;
using Core.Application.Common.Interfaces;
using Core.Application.Common.Interfaces.Repositories;
using Core.Application.Common.Options;
using Core.Domain.Media;

namespace Core.Application.Features.Media.Commands.CreateMediaUpload;

public sealed class CreateMediaUploadCommandHandler(
    ICallerContextService callerContextService,
    IMediaStorage storage,
    IMediaAssetRepository repository,
    IOptions<MediaOptions> options) : IRequestHandler<CreateMediaUploadCommand, Result<MediaUploadDto>>
{
    public async Task<Result<MediaUploadDto>> Handle(CreateMediaUploadCommand request, CancellationToken cancellationToken)
    {
        if (request.Kind != MediaKind.Image)
            return Result<MediaUploadDto>.Failure(Error.Validation("Media.KindNotSupported", "Only image upload is available."));

        var callerResult = await callerContextService.GetAsync(cancellationToken);
        if (!callerResult.IsSuccess)
            return Result<MediaUploadDto>.Failure(callerResult.Error);
        var caller = callerResult.Value!;

        // Media never goes to local disk: without R2 there is nowhere to upload to.
        if (!storage.IsAvailable)
            return Result<MediaUploadDto>.Failure(Error.Conflict("Media.StorageNotConfigured", "Media upload is not available: file storage is not set to Cloudflare R2."));

        var id = Guid.NewGuid();
        var asset = new MediaAsset
        {
            Id = id,
            WorkspaceId = caller.WorkspaceId,
            OwnerUserId = caller.UserId,
            Kind = MediaKind.Image,
            ObjectKey = $"media/{caller.WorkspaceId:N}/{id:N}{ExtensionFor(request.MimeType)}",
            MimeType = request.MimeType.ToLowerInvariant(),
            SizeBytes = request.SizeBytes,
            Width = request.Width,
            Height = request.Height,
        };

        var upload = await storage.CreatePresignedPutAsync(asset.ObjectKey, asset.MimeType, TimeSpan.FromMinutes(Math.Max(1, options.Value.UploadUrlMinutes)), cancellationToken);

        repository.Add(asset);
        await repository.SaveChangesAsync(cancellationToken);

        return Result<MediaUploadDto>.Success(new MediaUploadDto(id, upload.Url, upload.Headers, upload.ExpiresAt));
    }

    private static string ExtensionFor(string mimeType) => mimeType.ToLowerInvariant() switch
    {
        "image/jpeg" => ".jpg",
        "image/png" => ".png",
        _ => ".webp",
    };
}
