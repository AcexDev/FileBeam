namespace FileBeam.Contracts.Uploads;

public sealed record BatchUploadItemResult(
    string FileName,
    bool Success,
    string Message,
    UploadResponse? Upload);

public sealed record BatchUploadResult(
    int Total,
    int Succeeded,
    int Failed,
    IReadOnlyList<BatchUploadItemResult> Results);
