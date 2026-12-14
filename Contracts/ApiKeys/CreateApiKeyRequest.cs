namespace FileBeam.Contracts.ApiKeys;

public sealed class CreateApiKeyRequest
{
    public string Label { get; init; } = string.Empty;

    public string[]? Scopes { get; init; } = [];
}
