namespace Core.Application.Common.Options;

/// <summary>Limits for direct media upload (<c>Media:*</c>).</summary>
public sealed class MediaOptions
{
    public const string SectionName = "Media";

    public string[] AllowedImageTypes { get; init; } = ["image/jpeg", "image/png", "image/webp"];

    /// <summary>Largest image file, in bytes (the image processing default of 5 MB).</summary>
    public long MaxImageBytes { get; init; } = 5_242_880;

    /// <summary>Largest declared image width and height, in pixels.</summary>
    public int MaxImageWidth { get; init; } = 4096;
    public int MaxImageHeight { get; init; } = 4096;

    /// <summary>How long the presigned URL works.</summary>
    public int UploadUrlMinutes { get; init; } = 15;
}
