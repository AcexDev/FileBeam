using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using FileBeam.Data;
using FileBeam.Models;
using FileBeam.Responses;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FileBeam.Security;

public sealed class ApiKeyAuthenticationHandler
    : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public const string SchemeName = "ApiKey";

    private readonly FileBeamDbContext _db;

    public ApiKeyAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        System.Text.Encodings.Web.UrlEncoder encoder,
        FileBeamDbContext db)
        : base(options, logger, encoder)
    {
        _db = db;
    }


    protected override Task HandleChallengeAsync(
        Microsoft.AspNetCore.Authentication.AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Response.WriteAsJsonAsync(new ApiResponse<object>(
            false,
            "Authentication is required.",
            null,
            [],
            new { traceId = Context.TraceIdentifier }),
            Context.RequestAborted);
    }

    protected override Task HandleForbiddenAsync(
        Microsoft.AspNetCore.Authentication.AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        return Response.WriteAsJsonAsync(new ApiResponse<object>(
            false,
            "You are not authorized to perform this action.",
            null,
            [],
            new { traceId = Context.TraceIdentifier }),
            Context.RequestAborted);
    }
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var headerValue = Request.Headers.Authorization.ToString();

        if (!AuthenticationHeaderValue.TryParse(headerValue, out var authorization) ||
            !string.Equals(authorization.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(authorization.Parameter))
        {
            return AuthenticateResult.NoResult();
        }

        var presentedKey = authorization.Parameter;

        if (presentedKey.Length != 73 ||
            !presentedKey.StartsWith("upl_live_", StringComparison.Ordinal) ||
            !presentedKey[9..].All(Uri.IsHexDigit))
        {
            return AuthenticateResult.Fail("Invalid API key.");
        }

        var prefix = presentedKey[..18];
        var presentedHash = SHA256.HashData(Encoding.UTF8.GetBytes(presentedKey));

        var candidates = await _db.ApiKeys
            .Include(key => key.Account)
            .Where(key => key.KeyPrefix == prefix && key.RevokedAt == null)
            .ToListAsync(Context.RequestAborted);

        ApiKey? matchedKey = null;

        foreach (var candidate in candidates)
        {
            var storedHash = Encoding.ASCII.GetBytes(candidate.KeyHash);
            var actualHash = Encoding.ASCII.GetBytes(
                Convert.ToHexStringLower(presentedHash));

            if (storedHash.Length == actualHash.Length &&
                CryptographicOperations.FixedTimeEquals(storedHash, actualHash))
            {
                matchedKey = candidate;
                break;
            }
        }

        if (matchedKey is null || matchedKey.Account.Status != "active")
        {
            return AuthenticateResult.Fail("Invalid API key.");
        }

        matchedKey.LastUsedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(Context.RequestAborted);

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, matchedKey.AccountId.ToString()),
            new("api_key_id", matchedKey.Id.ToString())
        };

        if (matchedKey.Account.IsBootstrapOwner)
            claims.Add(new Claim("account_role", "bootstrap_owner"));

        claims.AddRange(matchedKey.Scopes.Select(scope => new Claim("scope", scope)));

        var identity = new ClaimsIdentity(claims, SchemeName);
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, SchemeName);

        return AuthenticateResult.Success(ticket);
    }
}
