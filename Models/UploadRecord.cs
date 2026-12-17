namespace FileBeam.Models;

public sealed class UploadRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid AccountId { get; set; }

    public Account Account { get; set; } = null!;

    public Guid? ApiKeyId { get; set; }

    public ApiKey? ApiKey { get; set; }

    public string StorageProvider { get; set; } = string.Empty;

    public string StorageObjectId { get; set; } = string.Empty;

    public string StorageKey { get; set; } = string.Empty;

    public string Url { get; set; } = string.Empty;

    public string OriginalFileName { get; set; } = string.Empty;

    public string? ContentType { get; set; }

    public string ResourceType { get; set; } = string.Empty;

    public string? Format { get; set; }

    public long Bytes { get; set; }

    public string Status { get; set; } = "ready";

    public DateTimeOffset? DirectUploadExpiresAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
