using System.Net;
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

    public DirectUploadPlan CreateDirectUpload(
        string fileName,
        string? contentType,
        Guid accountId)
    {
        var safeFileName = StorageMetadataHelper.NormalizeFileName(fileName);
        var objectId = Guid.NewGuid().ToString("N");
        var folder = $"filebeam/{accountId:D}";
        var objectKey = $"{folder}/{objectId}";
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var expiresAt = DateTimeOffset.UtcNow.AddMinutes(15);

        var parameters = new SortedDictionary<string, object>
        {
            ["folder"] = folder,
            ["public_id"] = objectId,
            ["timestamp"] = timestamp
        };

        var signature = _cloudinary.Api.SignParameters(parameters);
        var cloudName = _cloudinary.Api.Account.Cloud;
        var apiKey = _cloudinary.Api.Account.ApiKey;
        var uploadUrl = $"https://api.cloudinary.com/v1_1/{cloudName}/auto/upload";
        var resourceType = StorageMetadataHelper.ResolveResourceType(safeFileName, contentType);
        var format = StorageMetadataHelper.ResolveFormat(safeFileName);
        var downloadUrl = $"https://res.cloudinary.com/{cloudName}/{resourceType}/upload/{objectKey}";

        var formFields = new Dictionary<string, string>
        {
            ["api_key"] = apiKey,
            ["timestamp"] = timestamp.ToString(),
            ["signature"] = signature,
            ["folder"] = folder,
            ["public_id"] = objectId
        };

        return new DirectUploadPlan(
            Provider,
            objectId,
            objectKey,
            downloadUrl,
            resourceType,
            format,
            "POST",
            uploadUrl,
            new Dictionary<string, string>(),
            formFields,
            expiresAt);
    }

    public async Task<VerifiedStoredFile?> VerifyDirectUploadAsync(
        string objectKey,
        string resourceType,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var parsedResourceType = resourceType.ToLowerInvariant() switch
        {
            "image" => ResourceType.Image,
            "video" => ResourceType.Video,
            _ => ResourceType.Raw
        };

        var result = await _cloudinary.GetResourceAsync(
            new GetResourceParams(objectKey) { ResourceType = parsedResourceType });

        if (result.StatusCode == HttpStatusCode.NotFound)
            return null;

        if (result.Error is not null)
        {
            throw new FileStorageException(
                result.Error.Message ?? "Cloudinary verification failed.");
        }

        return new VerifiedStoredFile(result.Bytes, null);
    }
}
