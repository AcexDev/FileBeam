namespace FileBeam.Contracts.ApiKeys;

public sealed record CreateApiKeyResponse(
    Guid Id,
    string Key,
    string Warning);
