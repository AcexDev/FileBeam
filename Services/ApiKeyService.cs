using System.Security.Cryptography;
using System.Text;
using FileBeam.Data;
using FileBeam.Models;
using Microsoft.EntityFrameworkCore;

namespace FileBeam.Services;

public sealed record IssuedApiKey(Guid Id, string Secret);

public sealed record CreateApiKeyData(string Label, string[] Scopes);
public sealed record UpdateApiKeyData(string? Label, string[]? Scopes);

public sealed record ApiKeyDetails(
    Guid Id,
    string Label,
    string Prefix,
    string[] Scopes,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastUsedAt,
    DateTimeOffset? RevokedAt);

public sealed class ApiKeyService(FileBeamDbContext db)
{
    public async Task<IssuedApiKey> CreateAsync(
        Guid accountId,
        CreateApiKeyData data,
        CancellationToken cancellationToken = default)
    {
        var secret =
            $"upl_live_{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32))}";

        var hash = Convert.ToHexStringLower(
            SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

        var apiKey = new ApiKey
        {
            AccountId = accountId,
            Label = data.Label.Trim(),
            KeyPrefix = secret[..18],
            KeyHash = hash,
            Scopes = data.Scopes.Distinct(StringComparer.Ordinal).ToArray(),
            CreatedAt = DateTimeOffset.UtcNow
        };

        db.ApiKeys.Add(apiKey);
        await db.SaveChangesAsync(cancellationToken);

        return new IssuedApiKey(apiKey.Id, secret);
    }

    public async Task<IReadOnlyList<ApiKeyDetails>> ListAsync(
        Guid accountId,
        CancellationToken cancellationToken = default)
    {
        return await db.ApiKeys
            .Where(key => key.AccountId == accountId)
            .OrderByDescending(key => key.CreatedAt)
            .Select(key => new ApiKeyDetails(
                key.Id,
                key.Label,
                key.KeyPrefix,
                key.Scopes,
                key.CreatedAt,
                key.LastUsedAt,
                key.RevokedAt))
            .ToListAsync(cancellationToken);
    }

    public Task<ApiKeyDetails?> GetAsync(
        Guid accountId,
        Guid keyId,
        CancellationToken cancellationToken = default)
    {
        return db.ApiKeys
            .Where(key => key.AccountId == accountId && key.Id == keyId)
            .Select(key => new ApiKeyDetails(
                key.Id,
                key.Label,
                key.KeyPrefix,
                key.Scopes,
                key.CreatedAt,
                key.LastUsedAt,
                key.RevokedAt))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<ApiKeyDetails?> UpdateAsync(
        Guid accountId,
        Guid keyId,
        UpdateApiKeyData data,
        CancellationToken cancellationToken = default
    )
    {
        var apiKey = await db.ApiKeys.SingleOrDefaultAsync(
            apiKey => apiKey.Id == keyId && apiKey.AccountId == accountId,
            cancellationToken
        );

        if (apiKey is null)
        {
            return null;
        }

        if (data.Label is not null)
        {
            apiKey.Label = data.Label.Trim();
        }

         if (data.Scopes is not null)
        {
            apiKey.Scopes = data.Scopes
                .Distinct(StringComparer.Ordinal)
                .ToArray();
        }

        await db.SaveChangesAsync(cancellationToken);
        
        return new ApiKeyDetails(
            apiKey.Id,
            apiKey.Label,
            apiKey.KeyPrefix,
            apiKey.Scopes,
            apiKey.CreatedAt,
            apiKey.LastUsedAt,
            apiKey.RevokedAt);
    }
    public async Task<bool> RevokeAsync(
        Guid accountId,
        Guid keyId,
        CancellationToken cancellationToken = default)
    {
        var apiKey = await db.ApiKeys.SingleOrDefaultAsync(
            key => key.Id == keyId && key.AccountId == accountId,
            cancellationToken);

        if (apiKey is null)
        {
            return false;
        }

        if (apiKey.RevokedAt is null)
        {
            apiKey.RevokedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
        }

        return true;
    }
}
