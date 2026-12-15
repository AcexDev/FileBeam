namespace FileBeam.Contracts.ApiKeys;

public sealed record UpdateApiKeyRequest(
    string? Label,
    string[]? Scopes);
