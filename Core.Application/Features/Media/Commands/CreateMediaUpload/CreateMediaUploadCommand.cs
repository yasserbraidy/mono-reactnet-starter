using Core.Application.Common.Cqrs;
using Core.Domain.Media;

namespace Core.Application.Features.Media.Commands.CreateMediaUpload;

/// <summary>
/// Starts a direct image upload (<c>POST /media/uploads</c>): creates a Pending asset in the session workspace and returns a presigned PUT URL.
/// The client declares type, size and dimensions; the stored object is checked against them when the upload is marked done. Video is a later slice.
/// </summary>
public sealed record CreateMediaUploadCommand(MediaKind Kind, string MimeType, long SizeBytes, int Width, int Height) : ICommand<MediaUploadDto>;
