namespace FileBeam.Responses;

public sealed record ApiError(
    string? Field,
    string Message);
