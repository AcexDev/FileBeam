namespace FileBeam.Responses;

public sealed record ApiResponse<T>(
    bool Success,
    string Message,
    T? Data,
    IReadOnlyList<ApiError> Errors,
    object? Meta = null);
