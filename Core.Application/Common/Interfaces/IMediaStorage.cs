namespace Core.Application.Common.Interfaces;

/// <summary>What the object store says about a stored object (HEAD request).</summary>
public sealed record StoredObjectInfo(long SizeBytes, string? ContentType);

/// <summary>A presigned upload: PUT the file to <see cref="Url"/> with exactly these headers before <see cref="ExpiresAt"/>.</summary>
public sealed record PresignedUpload(string Url, IReadOnlyDictionary<string, string> Headers, DateTimeOffset ExpiresAt);

/// <summary>
/// Direct-to-storage media upload. Only the Cloudflare R2 provider implements it; the <c>Local</c> provider never stores media
/// (media goes to R2 only), so there <see cref="IsAvailable"/> is false and the upload endpoints answer 409.
/// </summary>
public interface IMediaStorage
{
    bool IsAvailable { get; }

    /// <summary>Presigned PUT for <paramref name="objectKey"/>. R2 cannot cap the length of a presigned PUT, so the size is checked afterwards with <see cref="HeadAsync"/>.</summary>
    Task<PresignedUpload> CreatePresignedPutAsync(string objectKey, string contentType, TimeSpan lifetime, CancellationToken cancellationToken = default);

    /// <summary>Size and content type of the stored object, or null when it does not exist.</summary>
    Task<StoredObjectInfo?> HeadAsync(string objectKey, CancellationToken cancellationToken = default);

    /// <summary>Deletes the object; an already missing object is not an error.</summary>
    Task DeleteObjectAsync(string objectKey, CancellationToken cancellationToken = default);
}
