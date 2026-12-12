namespace FileBeam.Models;

public sealed record ApiResponse<T>(
    bool Success,
    string Message,
    T? Data,
    IReadOnlyList<string> Errors,
    object? Meta = null);