using Microsoft.AspNetCore.Http;

namespace FileBeam.Services;

public sealed record StoredFile(
    string Provider,
    string ObjectId,
    string ObjectKey,
    string Url,
    string ResourceType,
    string? Format,
    long Bytes);

public interface IFileStorage
{
    string Provider { get; }

    Task<StoredFile> UploadAsync(
        IFormFile file,
        Guid accountId,
        CancellationToken cancellationToken);

    Task DeleteAsync(
        string objectKey,
        string resourceType,
        CancellationToken cancellationToken);

    string GetDownloadUrl(string objectKey, string storedUrl);
}

public interface IFileStorageRouter
{
    Task<StoredFile> UploadAsync(
        IFormFile file,
        Guid accountId,
        CancellationToken cancellationToken);

    Task DeleteAsync(
        string provider,
        string objectKey,
        string resourceType,
        CancellationToken cancellationToken);

    string GetDownloadUrl(string provider, string objectKey, string storedUrl);
}

public sealed class FileStorageException(
    string message,
    bool isFileSizeLimit = false) : Exception(message)
{
    public bool IsFileSizeLimit { get; } = isFileSizeLimit;
}
