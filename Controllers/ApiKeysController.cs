using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using FileBeam.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace FileBeam.Controllers;

public sealed class CreateApiKeyRequest
{
    [Required]
    [StringLength(200, MinimumLength = 1)]
    public string Label { get; init; } = string.Empty;

    [Required]
    [MinLength(1)]
    public string[] Scopes { get; init; } = [];
}

[ApiController]
[Route("v1/api-keys")]
[Authorize(Policy = "ApiKeysManage")]
[EnableRateLimiting("api")]
public sealed class ApiKeysController(ApiKeyService apiKeyService) : ControllerBase
{
    private static readonly HashSet<string> GrantableScopes =
    [
        "uploads:read",
        "uploads:write"
    ];

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
    {
        var accountId = GetAccountId();

        var keys = await apiKeyService.ListAsync(accountId, cancellationToken);

        return Ok(keys);
    }

    [HttpPost]
    public async Task<IActionResult> Create(
        CreateApiKeyRequest request,
        CancellationToken cancellationToken)
    {
        var accountId = GetAccountId();
        var callerScopes = User.FindAll("scope")
            .Select(claim => claim.Value)
            .ToHashSet(StringComparer.Ordinal);

        var requestedScopes = request.Scopes
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (requestedScopes.Any(scope =>
                !GrantableScopes.Contains(scope) || !callerScopes.Contains(scope)))
        {
            return BadRequest(new
            {
                error = "You can only grant upload scopes that your own key has."
            });
        }

        var issued = await apiKeyService.CreateAsync(
            accountId,
            new CreateApiKeyData(
                request.Label,
                requestedScopes
            ),
            cancellationToken);

        return StatusCode(StatusCodes.Status201Created, new
        {
            id = issued.Id,
            key = issued.Secret,
            warning = "Save this key now. Its secret will not be shown again."
        });
    }

    [HttpPatch("{id}")]
    public async Task<IActionResult> Update(
        Guid id,
        UpdateApiKeyData request,
        CancellationToken cancellationToken
    )
    {
        if (request.Label is null && request.Scopes is null)
        {
            return BadRequest(new
            {
                error = "Provide a label, scopes, or both."
            });
        }

        if (request.Label is not null && string.IsNullOrWhiteSpace(request.Label))
        {
            return BadRequest(new
            {
                error = "Label can not be blank."
            });
        }
        
        if (request.Scopes is not null)
        {
            if (request.Scopes.Length == 0)
            {
                return BadRequest(new
                {
                    error = "At least one scope is required."
                });
            }

            var callerScopes = User.FindAll("scope")
                .Select(claim => claim.Value)
                .ToHashSet(StringComparer.Ordinal);

            if (request.Scopes.Any(scope =>
                !GrantableScopes.Contains(scope) &&
                scope != "keys:manage"))
            {
                return BadRequest(new
                {
                    error = "One or more scopes are not supported."
                });
            }

            if (request.Scopes.Any(scope => !callerScopes.Contains(scope)))
            {
                return BadRequest(new{
                    error = "You can only assign scopes your key has."
                });
            }
        }

        try
        {
            var updated = await apiKeyService.UpdateAsync(
                GetAccountId(),
                id,
                request,
                cancellationToken);
            return updated is null ? NotFound() : Ok(updated);
        }

        catch (InvalidOperationException exception)
        {
            return BadRequest(new{ error = exception.Message});
        }

    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Revoke(
        Guid id,
        CancellationToken cancellationToken)
    {
        var revoked = await apiKeyService.RevokeAsync(
            GetAccountId(),
            id,
            cancellationToken);

        return revoked ? NoContent() : NotFound();
    }

    private Guid GetAccountId()
    {
        var accountId = User.FindFirstValue(ClaimTypes.NameIdentifier);

        return Guid.Parse(accountId!);
    }
}