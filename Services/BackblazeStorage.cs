using System.Net;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;

namespace FileBeam.Services;

public sealed class BackblazeStorage : IFileStorage
{
    public string Provider => "backblaze";

    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".3g2", ".3gp", ".asf", ".avi", ".flv", ".m2ts", ".m4v", ".mkv",
        ".mov", ".mp4", ".mpe", ".mpeg", ".mpg", ".mts", ".ogv", ".ts",
        ".vob", ".webm", ".wmv"
    };

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".avif", ".bmp", ".gif", ".heic", ".heif", ".ico", ".jpeg",
        ".jpg", ".png", ".svg", ".tif", ".tiff", ".webp"
    };

    private readonly IAmazonS3 _s3Client;
    private readonly string _bucketName;
    private readonly string _publicBaseUrl;
    private readonly bool _usePresignedUrls;
    private readonly TimeSpan _presignedUrlLifetime;

    public BackblazeStorage(IConfiguration configuration)
    {
        var keyId = configuration["Backblaze:KeyId"];
        var applicationKey = configuration["Backblaze:ApplicationKey"];
        var bucketName = configuration["Backblaze:BucketName"];
        var serviceUrl = configuration["Backblaze:ServiceUrl"];
        var publicBaseUrl = configuration["Backblaze:PublicBaseUrl"];

        if (string.IsNullOrWhiteSpace(keyId) ||
            string.IsNullOrWhiteSpace(applicationKey) ||
            string.IsNullOrWhiteSpace(bucketName) ||
            string.IsNullOrWhiteSpace(serviceUrl))
        {
            throw new InvalidOperationException(
                "Backblaze credentials are missing from configuration.");
        }

        _bucketName = bucketName.Trim();
        var normalizedServiceUrl = serviceUrl.Trim().TrimEnd('/');
        if (!normalizedServiceUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
            !normalizedServiceUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            normalizedServiceUrl = $"https://{normalizedServiceUrl}";
        }
        _usePresignedUrls = string.IsNullOrWhiteSpace(publicBaseUrl);
        _publicBaseUrl = _usePresignedUrls
            ? $"{normalizedServiceUrl}/{Uri.EscapeDataString(_bucketName)}"
            : publicBaseUrl!.Trim().TrimEnd('/');

        var configuredMinutes = int.TryParse(
            configuration["Backblaze:PresignedUrlMinutes"],
            out var minutes)
            ? minutes
            : 60;
        _presignedUrlLifetime = TimeSpan.FromMinutes(Math.Clamp(configuredMinutes, 1, 7 * 24 * 60));

        var config = new AmazonS3Config
        {
            ServiceURL = normalizedServiceUrl,
            ForcePathStyle = true
        };

        _s3Client = new AmazonS3Client(
            new BasicAWSCredentials(keyId.Trim(), applicationKey.Trim()),
            config);
    }

    public async Task<StoredFile> UploadAsync(
        IFormFile file,
        Guid accountId,
        CancellationToken cancellationToken)
    {
        var safeFileName = Path.GetFileName((file.FileName ?? string.Empty).Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(safeFileName))
            safeFileName = "upload";

        var objectId = Guid.NewGuid().ToString("N");
        var objectKey = $"filebeam/{accountId:D}/{objectId}/{safeFileName}";
        var contentType = string.IsNullOrWhiteSpace(file.ContentType)
            ? "application/octet-stream"
            : file.ContentType;

        await using var stream = file.OpenReadStream();
        var request = new PutObjectRequest
        {
            BucketName = _bucketName,
            Key = objectKey,
            InputStream = stream,
            AutoCloseStream = false,
            ContentType = contentType,
            UseChunkEncoding = false,
            DisablePayloadSigning = true
        };
        request.Headers.ContentLength = file.Length;

        try
        {
            await _s3Client.PutObjectAsync(request, cancellationToken);
        }
        catch (AmazonS3Exception exception)
        {
            throw new FileStorageException(
                exception.Message,
                exception.StatusCode == HttpStatusCode.RequestEntityTooLarge);
        }

        return new StoredFile(
            Provider,
            objectId,
            objectKey,
            BuildPublicUrl(objectKey),
            ResolveResourceType(safeFileName, contentType),
            ResolveFormat(safeFileName),
            file.Length);
    }

    public async Task DeleteAsync(
        string objectKey,
        string resourceType,
        CancellationToken cancellationToken)
    {
        var request = new DeleteObjectRequest
        {
            BucketName = _bucketName,
            Key = objectKey
        };

        try
        {
            await _s3Client.DeleteObjectAsync(request, cancellationToken);
        }
        catch (AmazonS3Exception exception)
        {
            throw new FileStorageException(exception.Message);
        }
    }

    public string GetDownloadUrl(string objectKey, string storedUrl)
    {
        if (!_usePresignedUrls)
            return storedUrl;

        var request = new GetPreSignedUrlRequest
        {
            BucketName = _bucketName,
            Key = objectKey,
            Verb = HttpVerb.GET,
            Expires = DateTime.UtcNow.Add(_presignedUrlLifetime)
        };

        return _s3Client.GetPreSignedURL(request);
    }

    private string BuildPublicUrl(string objectKey)
    {
        var escapedKey = string.Join(
            '/',
            objectKey.Split('/').Select(Uri.EscapeDataString));

        return $"{_publicBaseUrl}/{escapedKey}";
    }

    private static string ResolveResourceType(string fileName, string contentType)
    {
        var extension = Path.GetExtension(fileName);
        if (contentType.StartsWith("video/", StringComparison.OrdinalIgnoreCase) ||
            VideoExtensions.Contains(extension))
        {
            return "video";
        }

        if (contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase) ||
            ImageExtensions.Contains(extension))
        {
            return "image";
        }

        return "raw";
    }

    private static string? ResolveFormat(string fileName)
    {
        var extension = Path.GetExtension(fileName).TrimStart('.');
        return string.IsNullOrWhiteSpace(extension)
            ? null
            : extension.ToLowerInvariant();
    }
}
