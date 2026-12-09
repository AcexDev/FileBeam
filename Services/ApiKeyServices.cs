using System.Security.Cryptography;
using System.Text;
using FileBeam.Data;
using FileBeam.Models;

namespace FileBeam.Services;

public sealed record IssuedApiKey(Guid Id, string Secret);

public sealed class ApiKeyService(FileBeamDbContext db)
{
    public async Task<IssuedApiKey> CreateAsync(
        Guid accountId,
        string label,
        CancellationToken cancellationToken = default)
    {
        var secret = $"upl_live_{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32))}";
        var hash = Convert.ToHexStringLower(
            SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

        var apiKey = new ApiKey
        {
            AccountId = accountId,
            Label = label,
            KeyPrefix = secret[..18],
            KeyHash = hash,
            Scopes = ["uploads:write", "uploads:read"],
            CreatedAt = DateTimeOffset.UtcNow
        };

        db.ApiKeys.Add(apiKey);
        await db.SaveChangesAsync(cancellationToken);

        return new IssuedApiKey(apiKey.Id, secret);
    }
}