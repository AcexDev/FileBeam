namespace FileBeam.Contracts.Uploads;

public sealed record DirectUploadResponse(
    Guid Id,
    string Method,
    string UploadUrl,
    IReadOnlyDictionary<string, string> Headers,
    IReadOnlyDictionary<string, string>? FormFields,
    DateTimeOffset ExpiresAt);
