using System.Text.Json;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Logging;
using Core.Application.Common.Interfaces;

namespace Core.Infrastructure.FileStorage;

/// <summary>
/// Cloudflare R2 (S3-compatible object storage) — replaces the never-implemented
/// <c>CloudinaryFileStorageService</c> stub as the production <see cref="IFileStorageService"/>.
/// Credentials are read at call time from the <c>cloudflare-storage</c> <c>AppIntegration</c> row
/// via <see cref="IAppIntegrationSettingsProvider"/>, never from <c>appsettings.json</c> — same
/// pattern as every other provider integration (see Phase 11 in Plan.md).
///
/// R2 API credentials are a pair: an access key id (identifying, not sensitive on its own — kept
/// in <c>SettingsJson</c>) and a secret access key (the actual secret, in
/// <c>AppIntegration.SecretEncrypted</c>). The bucket itself is private by default; serving
/// uploaded files publicly requires either the bucket's r2.dev subdomain (dev/testing only) or a
/// custom domain connected to the bucket — whichever the admin configured is what
/// <see cref="CloudflareSettings.PublicBaseUrl"/> holds.
/// </summary>
public sealed class CloudflareFileStorageService(
    IAppIntegrationSettingsProvider settingsProvider,
    ILogger<CloudflareFileStorageService> logger) : IFileStorageService, IMediaStorage
{
    private const string IntegrationCode = "cloudflare-storage";

    public async Task<string> UploadAsync(Stream stream, string fileName, string contentType, CancellationToken cancellationToken = default)
    {
        var (client, settings) = await GetClientAsync(cancellationToken);
        using var _ = client;

        await client.PutObjectAsync(new PutObjectRequest
        {
            BucketName = settings.BucketName,
            Key = fileName,
            InputStream = stream,
            ContentType = contentType,
            DisablePayloadSigning = true, // R2 doesn't support chunked/streamed signing (SigV4 streaming)
        }, cancellationToken);

        return $"{settings.PublicBaseUrl.TrimEnd('/')}/{fileName}";
    }

    public async Task DeleteAsync(string url, CancellationToken cancellationToken = default)
    {
        var (client, settings) = await GetClientAsync(cancellationToken);
        using var _ = client;

        // Only delete a key this provider created: under our own public base URL, one flat .webp name.
        if (!StorageUrlOwnership.TryGetOwnedFileName(url, settings.PublicBaseUrl, out var key))
        {
            logger.LogWarning("CloudflareFileStorageService refused to delete a URL that is not under its own public base URL");
            return;
        }

        try
        {
            await client.DeleteObjectAsync(settings.BucketName, key, cancellationToken);
        }
        catch (AmazonS3Exception ex)
        {
            // Deleting an already-gone object shouldn't fail the caller's flow (matches
            // LocalFileStorageService's File.Exists check-first behavior).
            logger.LogWarning(ex, "CloudflareFileStorageService delete failed for Key={Key} — treating as already removed", key);
        }
    }

    // ── IMediaStorage: direct upload with presigned URLs (the API never receives the bytes) ──────────────

    public bool IsAvailable => true;

    public async Task<PresignedUpload> CreatePresignedPutAsync(string objectKey, string contentType, TimeSpan lifetime, CancellationToken cancellationToken = default)
    {
        var (client, settings) = await GetClientAsync(cancellationToken);
        using var _ = client;

        var expires = DateTime.UtcNow.Add(lifetime);
        var url = client.GetPreSignedURL(new GetPreSignedUrlRequest
        {
            BucketName = settings.BucketName,
            Key = objectKey,
            Verb = HttpVerb.PUT,
            Expires = expires,
            ContentType = contentType,
        });
        return new PresignedUpload(url, new Dictionary<string, string> { ["Content-Type"] = contentType }, new DateTimeOffset(expires, TimeSpan.Zero));
    }

    public async Task<StoredObjectInfo?> HeadAsync(string objectKey, CancellationToken cancellationToken = default)
    {
        var (client, settings) = await GetClientAsync(cancellationToken);
        using var _ = client;
        try
        {
            var meta = await client.GetObjectMetadataAsync(settings.BucketName, objectKey, cancellationToken);
            return new StoredObjectInfo(meta.ContentLength, meta.Headers.ContentType);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task DeleteObjectAsync(string objectKey, CancellationToken cancellationToken = default)
    {
        var (client, settings) = await GetClientAsync(cancellationToken);
        using var _ = client;
        try
        {
            await client.DeleteObjectAsync(settings.BucketName, objectKey, cancellationToken);
        }
        catch (AmazonS3Exception ex)
        {
            logger.LogWarning(ex, "CloudflareFileStorageService media delete failed for Key={Key} - treating as already removed", objectKey);
        }
    }

    private async Task<(AmazonS3Client Client, CloudflareSettings Settings)> GetClientAsync(CancellationToken cancellationToken)
    {
        var credential = await settingsProvider.GetAsync(IntegrationCode, cancellationToken)
            ?? throw new InvalidOperationException(
                "Cloudflare storage isn't configured or is disabled — set it up via the Integrations settings page first.");

        if (string.IsNullOrEmpty(credential.SettingsJson))
            throw new InvalidOperationException("Cloudflare storage is missing its settings (accountId, bucketName, accessKeyId, publicBaseUrl).");

        var settings = JsonSerializer.Deserialize<CloudflareSettings>(
            credential.SettingsJson,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException("Cloudflare storage settings failed to parse.");

        var config = new AmazonS3Config
        {
            ServiceURL = $"https://{settings.AccountId}.r2.cloudflarestorage.com",
            ForcePathStyle = true,
        };

        var client = new AmazonS3Client(
            new BasicAWSCredentials(settings.AccessKeyId, credential.Secret),
            config);

        return (client, settings);
    }

    private sealed record CloudflareSettings(string AccountId, string BucketName, string AccessKeyId, string PublicBaseUrl);
}
