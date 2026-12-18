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

public sealed record DirectUploadPlan(
    string Provider,
    string ObjectId,
    string ObjectKey,
    string Url,
    string ResourceType,
    string? Format,
    string Method,
    string UploadUrl,
    IReadOnlyDictionary<string, string> Headers,
    IReadOnlyDictionary<string, string>? FormFields,
    DateTimeOffset ExpiresAt);

public sealed record VerifiedStoredFile(
    long Bytes,
    string? ContentType);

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

    DirectUploadPlan CreateDirectUpload(
        string fileName,
        string? contentType,
        Guid accountId);

    Task<VerifiedStoredFile?> VerifyDirectUploadAsync(
        string objectKey,
        string resourceType,
        CancellationToken cancellationToken);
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

    DirectUploadPlan CreateDirectUpload(
        string fileName,
        string? contentType,
        Guid accountId);

    Task<VerifiedStoredFile?> VerifyDirectUploadAsync(
        string provider,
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
