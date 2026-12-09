namespace FileBeam.Models;

public sealed class UploadRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid AccountId { get; set; }

    public Account Account { get; set; } = null!;

    public Guid? ApiKeyId { get; set; }

    public ApiKey? ApiKey { get; set; }

    public string CloudinaryAssetId { get; set; } = string.Empty;

    public string CloudinaryPublicId { get; set; } = string.Empty;

    public string SecureUrl { get; set; } = string.Empty;

    public string OriginalFileName { get; set; } = string.Empty;

    public string? ContentType { get; set; }

    public string ResourceType { get; set; } = string.Empty;

    public string? Format { get; set; }

    public long Bytes { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}