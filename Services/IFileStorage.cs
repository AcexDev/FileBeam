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
    Task<StoredFile> UploadAsync(
        IFormFile file,
        Guid accountId,
        CancellationToken cancellationToken);

    Task DeleteAsync(
        string objectKey,
        string resourceType,
        CancellationToken cancellationToken);
}

public sealed class FileStorageException(
    string message,
    bool isFileSizeLimit = false) : Exception(message)
{
    public bool IsFileSizeLimit { get; } = isFileSizeLimit;
}
