using CloudinaryDotNet;
using CloudinaryDotNet.Actions;
using CloudinaryAccount = CloudinaryDotNet.Account;

namespace FileBeam.Services;

public sealed class CloudinaryStorage : IFileStorage
{
    public string Provider => "cloudinary";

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
            new CloudinaryAccount(cloudName, apiKey, apiSecret));
        _cloudinary.Api.Secure = true;
    }

    public async Task<StoredFile> UploadAsync(
        IFormFile file,
        Guid accountId,
        CancellationToken cancellationToken)
    {
        var safeFileName = Path.GetFileName(file.FileName.Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(safeFileName))
            safeFileName = "upload";

        await using var stream = file.OpenReadStream();
        var parameters = new RawUploadParams
        {
            File = new FileDescription(safeFileName, stream),
            AssetFolder = $"filebeam/{accountId:D}"
        };

        var result = await _cloudinary.UploadAsync(parameters, "auto", cancellationToken);
        if (result.Error is not null)
        {
            var errorMessage = result.Error.Message ?? "Cloudinary upload failed.";
            var isFileSizeLimit = errorMessage.Contains(
                "File size too large",
                StringComparison.OrdinalIgnoreCase);
            throw new FileStorageException(errorMessage, isFileSizeLimit);
        }

        return new StoredFile(
            "cloudinary",
            result.AssetId,
            result.PublicId,
            result.SecureUrl?.ToString() ?? string.Empty,
            result.ResourceType,
            result.Format,
            result.Bytes);
    }

    public async Task DeleteAsync(
        string objectKey,
        string resourceType,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var parsedResourceType = resourceType.ToLowerInvariant() switch
        {
            "image" => ResourceType.Image,
            "video" => ResourceType.Video,
            "raw" => ResourceType.Raw,
            _ => throw new FileStorageException($"Unsupported resource type '{resourceType}'.")
        };

        var parameters = new DeletionParams(objectKey)
        {
            ResourceType = parsedResourceType,
            Invalidate = true
        };

        var result = await _cloudinary.DestroyAsync(parameters);
        if (result.Error is not null)
        {
            throw new FileStorageException(
                result.Error.Message ?? "Cloudinary deletion failed.");
        }
    }

    public string GetDownloadUrl(string objectKey, string storedUrl) => storedUrl;
}
