using CloudinaryDotNet;
using CloudinaryDotNet.Actions;

namespace Bluddit.Api.Helpers;

public static class CloudinaryImageHelper
{
    private static readonly string[] AllowedImageTypes = ["image/jpeg", "image/png", "image/webp"];
    private const long MaxImageSizeBytes = 5 * 1024 * 1024; // 5 MB

    public static async Task<IResult?> ValidateImageAsync(IFormFile file, string label)
    {
        if (file.Length == 0)
            return Results.BadRequest(new { message = $"{label}: file cannot be empty." });

        if (!AllowedImageTypes.Contains(file.ContentType, StringComparer.OrdinalIgnoreCase))
            return Results.BadRequest(new { message = $"{label}: only JPG, PNG, and WebP images are allowed." });

        if (file.Length > MaxImageSizeBytes)
            return Results.BadRequest(new { message = $"{label}: image size cannot exceed 5 MB." });

        var header = new byte[12];
        await using var stream = file.OpenReadStream();
        var bytesRead = await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false);

        var isJpeg = bytesRead >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF;
        var isPng = bytesRead >= 8 && header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E &&
                    header[3] == 0x47 && header[4] == 0x0D && header[5] == 0x0A && header[6] == 0x1A &&
                    header[7] == 0x0A;
        var isWebp = bytesRead >= 12 && header[0] == (byte)'R' && header[1] == (byte)'I' &&
                     header[2] == (byte)'F' && header[3] == (byte)'F' &&
                     header[8] == (byte)'W' && header[9] == (byte)'E' &&
                     header[10] == (byte)'B' && header[11] == (byte)'P';

        if (!isJpeg && !isPng && !isWebp)
            return Results.BadRequest(new { message = $"{label}: invalid or unsupported image file." });

        return null;
    }

    public static async Task<(string? Url, string? Error)> UploadImageAsync(
        Cloudinary cloudinary,
        IFormFile file,
        string publicId)
    {
        await using var stream = file.OpenReadStream();
        var fileName = string.IsNullOrWhiteSpace(file.FileName) ? "upload" : file.FileName;

        var uploadResult = await cloudinary.UploadAsync(new ImageUploadParams
        {
            File = new FileDescription(fileName, stream),
            PublicId = publicId,
            Overwrite = true,
            Invalidate = true
        });

        if (uploadResult.Error != null)
            return (null, uploadResult.Error.Message);

        if (uploadResult.SecureUrl == null)
            return (null, "Cloudinary did not return a URL.");

        return (uploadResult.SecureUrl.ToString(), null);
    }

    public static bool IsCloudinaryUrl(string? url) =>
        !string.IsNullOrWhiteSpace(url) &&
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        (uri.Host.Equals("res.cloudinary.com", StringComparison.OrdinalIgnoreCase) ||
         uri.Host.EndsWith(".cloudinary.com", StringComparison.OrdinalIgnoreCase));

    public static async Task TryDeleteImageAsync(Cloudinary cloudinary, string publicId)
    {
        try
        {
            await cloudinary.DestroyAsync(new DeletionParams(publicId));
        }
        catch
        {
            // Best-effort cleanup so a Cloudinary failure doesn't mask the primary result
        }
    }

    public static async Task TryDeleteImageIfCloudinaryAsync(Cloudinary cloudinary, string? url, string publicId)
    {
        if (!IsCloudinaryUrl(url))
            return;

        await TryDeleteImageAsync(cloudinary, publicId);
    }
}
