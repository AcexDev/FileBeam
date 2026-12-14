using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using FileBeam.Data;
using FileBeam.Models;
using FileBeam.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FileBeam.Controllers;

public sealed class CreateAccountRequest
{
    [Required]
    [StringLength(200, MinimumLength = 1)]
    public string Name { get; init; } = string.Empty;
}

[ApiController]
[Route("v1/accounts")]
[Authorize(Policy = "BootstrapOwner")]
[EnableRateLimiting("api")]
public sealed class AccountsController(
    FileBeamDbContext db,
    ApiKeyService apiKeyService,
    AccountCreationSecretProtector secretProtector,
    ILogger<AccountsController> logger) : ControllerBase
{
    private const string IdempotencyConstraint = "ux_account_creation_idempotency_owner_key";

    private static readonly string[] InitialScopes =
    [
        "uploads:read",
        "uploads:write",
        "keys:manage"
    ];

    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<CreateAccountResponse>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Create(
        CreateAccountRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        var name = request.Name.Trim();
        if (name.Length == 0)
            return BadRequest(Failure("Invalid account name.", "Name cannot be blank."));

        if (string.IsNullOrWhiteSpace(idempotencyKey) ||
            idempotencyKey.Length > 128 ||
            idempotencyKey.Any(char.IsControl))
        {
            return BadRequest(Failure(
                "A valid Idempotency-Key header is required.",
                "Use a unique client-generated value up to 128 characters, such as a UUID."));
        }

        if (!secretProtector.IsConfigured)
        {
            logger.LogError(
                "Account creation is unavailable because its encryption key is missing or invalid. TraceId: {TraceId}",
                HttpContext.TraceIdentifier);
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                Failure("Account creation is not configured."));
        }

        var ownerAccountId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var idempotencyKeyHash = Hash(idempotencyKey.Trim());
        var requestHash = Hash($"create-account:v1\n{name}");
        var existing = await db.AccountCreationIdempotencies
            .AsNoTracking()
            .SingleOrDefaultAsync(
                row => row.OwnerAccountId == ownerAccountId &&
                       row.IdempotencyKeyHash == idempotencyKeyHash,
                cancellationToken);

        if (existing is not null)
            return await ReplayOrConflictAsync(existing, requestHash, cancellationToken);

        try
        {
            var (account, issuedKey) = await CreateAndStoreAsync(
                ownerAccountId,
                idempotencyKeyHash,
                requestHash,
                name,
                cancellationToken);

            logger.LogInformation(
                "Created account {AccountId}. TraceId: {TraceId}",
                account.Id,
                HttpContext.TraceIdentifier);

            return CreatedResponse(
                account.Id,
                account.Name,
                account.CreatedAt,
                issuedKey.Id,
                issuedKey.Secret);
        }
        catch (DbUpdateException exception) when (IsIdempotencyKeyConflict(exception))
        {
            // A concurrent request with the same key won the unique-index race. Its transaction
            // has committed; discard this failed unit of work and replay the winning response.
            db.ChangeTracker.Clear();
            var winner = await db.AccountCreationIdempotencies
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    row => row.OwnerAccountId == ownerAccountId &&
                           row.IdempotencyKeyHash == idempotencyKeyHash,
                    cancellationToken);

            if (winner is null)
                throw;

            return await ReplayOrConflictAsync(winner, requestHash, cancellationToken);
        }
    }

    private async Task<(Account Account, IssuedApiKey IssuedKey)> CreateAndStoreAsync(
        Guid ownerAccountId,
        string idempotencyKeyHash,
        string requestHash,
        string name,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        var account = new Account { Name = name };
        db.Accounts.Add(account);
        await db.SaveChangesAsync(cancellationToken);

        var issuedKey = await apiKeyService.CreateAsync(
            account.Id,
            new CreateApiKeyData("Initial API key", InitialScopes),
            cancellationToken);

        db.AccountCreationIdempotencies.Add(new AccountCreationIdempotency
        {
            OwnerAccountId = ownerAccountId,
            IdempotencyKeyHash = idempotencyKeyHash,
            RequestHash = requestHash,
            AccountId = account.Id,
            ApiKeyId = issuedKey.Id,
            ProtectedApiKey = secretProtector.Protect(issuedKey.Secret),
            CreatedAt = DateTimeOffset.UtcNow
        });

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (account, issuedKey);
    }

    private async Task<IActionResult> ReplayOrConflictAsync(
        AccountCreationIdempotency row,
        string requestHash,
        CancellationToken cancellationToken)
    {
        if (!string.Equals(row.RequestHash, requestHash, StringComparison.Ordinal))
        {
            return Conflict(Failure(
                "The Idempotency-Key was already used for a different request.",
                "Use a new key for a new account creation request."));
        }

        var account = await db.Accounts
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == row.AccountId, cancellationToken);

        if (account is null)
            throw new InvalidOperationException("The idempotent account-creation record is inconsistent.");

        var secret = secretProtector.Unprotect(row.ProtectedApiKey);
        return CreatedResponse(
            account.Id,
            account.Name,
            account.CreatedAt,
            row.ApiKeyId,
            secret);
    }

    private IActionResult CreatedResponse(
        Guid accountId,
        string name,
        DateTimeOffset createdAt,
        Guid apiKeyId,
        string initialApiKey) =>
        StatusCode(
            StatusCodes.Status201Created,
            Success("Account created successfully. Retries with the same Idempotency-Key replay the initial API key.",
                new CreateAccountResponse(
                    accountId,
                    name,
                    createdAt,
                    new InitialAccountApiKey(
                        apiKeyId,
                        initialApiKey,
                        InitialScopes))));

    private static bool IsIdempotencyKeyConflict(DbUpdateException exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgresException &&
                postgresException.SqlState == PostgresErrorCodes.UniqueViolation &&
                postgresException.ConstraintName == IdempotencyConstraint)
            {
                return true;
            }
        }

        return false;
    }

    private static string Hash(string value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private ApiResponse<T> Success<T>(string message, T data) =>
        new(true, message, data, [], new { traceId = HttpContext.TraceIdentifier });

    private ApiResponse<object> Failure(string message, params string[] errors) =>
        new(false, message, null, errors, new { traceId = HttpContext.TraceIdentifier });
}

public sealed record CreateAccountResponse(
    Guid Id,
    string Name,
    DateTimeOffset CreatedAt,
    InitialAccountApiKey InitialApiKey);

public sealed record InitialAccountApiKey(
    Guid Id,
    string Secret,
    IReadOnlyList<string> Scopes);
