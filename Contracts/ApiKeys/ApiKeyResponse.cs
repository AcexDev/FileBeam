namespace FileBeam.Contracts.ApiKeys;

public sealed record ApiKeyResponse(
    Guid Id,
    string Label,
    string Prefix,
    string[] Scopes,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastUsedAt,
    DateTimeOffset? RevokedAt);
