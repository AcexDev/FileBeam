using CloudinaryDotNet;
using CloudinaryDotNet.Actions;

namespace FileBeam.Services;

public sealed record StoredCloudinaryAsset(
    string AssetId,
    string PublicId,
    string SecureUrl,
    string ResourceType,
    string? Format,
    long Bytes);

public sealed class CloudinaryStorage
{
    private readonly Cloudinary _cloudinary;

    public CloudinaryStorage(IConfiguration configuration)
    {
        var cloudName = configuration["Cloudinary:CloudName"];
        var apiKey = configuration["Cloudinary:ApiKey"];
        var apiSecret = configuration["Cloudinary:ApiSecret"];

        if (string.IsNullOrWhiteSpace(cloudName) ||
            string.IsNullOrWhiteSpace(apiKey) ||
            string.IsNullOrWhiteSpace(apiSecret))
        {
            throw new InvalidOperationException(
                "Cloudinary credentials are missing from configuration.");
        }

        _cloudinary = new Cloudinary(
            new Account(cloudName, apiKey, apiSecret));

        _cloudinary.Api.Secure = true;
    }

    public async Task<StoredCloudinaryAsset> UploadAsync(
        IFormFile file,
        Guid accountId,
        CancellationToken cancellationToken)
    {
        var safeFileName = Path.GetFileName(file.FileName.Replace('\\', '/'));

        if (string.IsNullOrWhiteSpace(safeFileName))
        {
            safeFileName = "upload";
        }

        await using var stream = file.OpenReadStream();

        var parameters = new RawUploadParams
        {
            File = new FileDescription(safeFileName, stream),
            AssetFolder = $"filebeam/{accountId:D}"
        };

        var result = await _cloudinary.UploadAsync(
            parameters,
            "auto",
            cancellationToken);

        if (result.Error is not null)
        {
            throw new CloudinaryUploadException(result.Error.Message);
        }

        return new StoredCloudinaryAsset(
            result.AssetId,
            result.PublicId,
            result.SecureUrl?.ToString() ?? string.Empty,
            result.ResourceType,
            result.Format,
            result.Bytes);
    }
}

public sealed class CloudinaryUploadException(string message)
    : Exception(message);