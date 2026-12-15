namespace FileBeam.Contracts.Auth;

public sealed record WhoAmIResponse(
    bool Authenticated,
    string? AccountId,
    string? ApiKeyId,
    IReadOnlyList<string> Scopes);
