namespace FileBeam.Models;

public sealed class AccountCreationIdempotency
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid OwnerAccountId { get; set; }

    public string IdempotencyKeyHash { get; set; } = string.Empty;

    public string RequestHash { get; set; } = string.Empty;

    public Guid AccountId { get; set; }

    public Guid ApiKeyId { get; set; }

    public string ProtectedApiKey { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
