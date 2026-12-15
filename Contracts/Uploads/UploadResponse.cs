namespace FileBeam.Contracts.Uploads;

public sealed record UploadResponse(
    Guid Id,
    string Url,
    string FileName,
    string? ContentType,
    string ResourceType,
    string? Format,
    long Bytes,
    DateTimeOffset CreatedAt);
