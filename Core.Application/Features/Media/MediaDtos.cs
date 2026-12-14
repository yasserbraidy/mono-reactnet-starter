using Core.Domain.Media;

namespace Core.Application.Features.Media;

/// <summary>Where and how to upload: PUT the file to <paramref name="UploadUrl"/> with exactly these headers, then call mark-uploaded.</summary>
public sealed record MediaUploadDto(Guid Id, string UploadUrl, IReadOnlyDictionary<string, string> Headers, DateTimeOffset ExpiresAt);

public sealed record MediaStatusDto(Guid Id, MediaKind Kind, MediaStatus Status, string? FailureReason, DateTimeOffset? ReadyAt);
