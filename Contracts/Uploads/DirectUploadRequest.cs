namespace FileBeam.Contracts.Uploads;

public sealed record DirectUploadRequest(
    string FileName,
    string? ContentType);
