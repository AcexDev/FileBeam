namespace FileBeam.Services;

public sealed class FileStorageRouter : IFileStorageRouter
{
    private readonly IReadOnlyDictionary<string, IFileStorage> _storages;
    private readonly IFileStorage _activeStorage;

    public FileStorageRouter(
        IEnumerable<IFileStorage> storages,
        IConfiguration configuration)
    {
        var map = new Dictionary<string, IFileStorage>(StringComparer.OrdinalIgnoreCase);
        foreach (var storage in storages)
            map[storage.Provider] = storage;

        _storages = map;

        var configuredProvider = configuration["Storage:Provider"];
        var activeProvider = string.IsNullOrWhiteSpace(configuredProvider)
            ? "cloudinary"
            : configuredProvider.Trim();

        if (!_storages.TryGetValue(activeProvider, out var activeStorage))
        {
            throw new InvalidOperationException(
                $"Configured storage provider '{activeProvider}' is not registered or is missing credentials.");
        }

        _activeStorage = activeStorage;
    }

    public Task<StoredFile> UploadAsync(
        IFormFile file,
        Guid accountId,
        CancellationToken cancellationToken) =>
        _activeStorage.UploadAsync(file, accountId, cancellationToken);

    public Task DeleteAsync(
        string provider,
        string objectKey,
        string resourceType,
        CancellationToken cancellationToken)
    {
        if (!_storages.TryGetValue(provider, out var storage))
        {
            throw new FileStorageException(
                $"Storage provider '{provider}' is not configured.");
        }

        return storage.DeleteAsync(objectKey, resourceType, cancellationToken);
    }

    public string GetDownloadUrl(string provider, string objectKey, string storedUrl) =>
        _storages.TryGetValue(provider, out var storage)
            ? storage.GetDownloadUrl(objectKey, storedUrl)
            : storedUrl;

    public DirectUploadPlan CreateDirectUpload(
        string fileName,
        string? contentType,
        Guid accountId) =>
        _activeStorage.CreateDirectUpload(fileName, contentType, accountId);

    public Task<VerifiedStoredFile?> VerifyDirectUploadAsync(
        string provider,
        string objectKey,
        string resourceType,
        CancellationToken cancellationToken)
    {
        if (!_storages.TryGetValue(provider, out var storage))
        {
            throw new FileStorageException(
                $"Storage provider '{provider}' is not configured.");
        }

        return storage.VerifyDirectUploadAsync(objectKey, resourceType, cancellationToken);
    }
}
