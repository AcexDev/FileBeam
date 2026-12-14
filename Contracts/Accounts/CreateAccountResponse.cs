namespace FileBeam.Contracts.Accounts;

public sealed record CreateAccountResponse(
    Guid Id,
    string Name,
    DateTimeOffset CreatedAt,
    InitialAccountApiKey InitialApiKey);

public sealed record InitialAccountApiKey(
    Guid Id,
    string Secret,
    IReadOnlyList<string> Scopes);
