using Core.Application.Common.Cqrs;

namespace Core.Application.Features.Media.Commands.MarkMediaUploaded;

/// <summary>
/// The owner says the file is uploaded (<c>POST /media/{id}/uploaded</c>). The stored object is checked (exists, size and content type as declared):
/// a match moves the asset to Uploaded, a mismatch fails it and deletes the object. Calling it again on an Uploaded asset changes nothing.
/// </summary>
public sealed record MarkMediaUploadedCommand(Guid Id) : ICommand<MediaStatusDto>;
