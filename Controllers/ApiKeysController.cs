using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using FileBeam.Models;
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
    private static readonly HashSet<string> GrantableScopes = ["uploads:read", "uploads:write"];

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ApiKeySummary>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
    {
        var keys = await apiKeyService.ListAsync(GetAccountId(), cancellationToken);
        return Ok(OkResponse("API keys retrieved successfully.", keys));
    }

    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Create(CreateApiKeyRequest request, CancellationToken cancellationToken)
    {
        var accountId = GetAccountId();
        var callerScopes = User.FindAll("scope").Select(claim => claim.Value).ToHashSet(StringComparer.Ordinal);
        var requestedScopes = request.Scopes.Distinct(StringComparer.Ordinal).ToArray();

        if (requestedScopes.Any(scope => !GrantableScopes.Contains(scope) || !callerScopes.Contains(scope)))
            return BadRequest(Failure("Requested scopes are not allowed.", "You can only grant upload scopes that your own key has."));

        var issued = await apiKeyService.CreateAsync(accountId,
            new CreateApiKeyData(request.Label, requestedScopes), cancellationToken);

        var data = new
        {
            id = issued.Id,
            key = issued.Secret,
            warning = "Save this key now. Its secret will not be shown again."
        };
        return StatusCode(StatusCodes.Status201Created,
            OkResponse("API key created successfully.", data));
    }

    [HttpPatch("{id}")]
    [ProducesResponseType(typeof(ApiResponse<ApiKeySummary>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Update(Guid id, UpdateApiKeyData request, CancellationToken cancellationToken)
    {
        if (request.Label is null && request.Scopes is null)
            return BadRequest(Failure("No changes provided.", "Provide a label, scopes, or both."));
        if (request.Label is not null && string.IsNullOrWhiteSpace(request.Label))
            return BadRequest(Failure("Invalid label.", "Label cannot be blank."));

        if (request.Scopes is not null)
        {
            if (request.Scopes.Length == 0)
                return BadRequest(Failure("Invalid scopes.", "At least one scope is required."));

            var callerScopes = User.FindAll("scope").Select(claim => claim.Value).ToHashSet(StringComparer.Ordinal);
            if (request.Scopes.Any(scope => !GrantableScopes.Contains(scope) && scope != "keys:manage"))
                return BadRequest(Failure("Unsupported scope.", "One or more scopes are not supported."));
            if (request.Scopes.Any(scope => !callerScopes.Contains(scope)))
                return BadRequest(Failure("Scope grant denied.", "You can only assign scopes your key has."));
        }

        try
        {
            var updated = await apiKeyService.UpdateAsync(GetAccountId(), id, request, cancellationToken);
            return updated is null
                ? NotFound(Failure("The API key was not found."))
                : Ok(OkResponse("API key updated successfully.", updated));
        }
        catch (InvalidOperationException exception)
        {
            return BadRequest(Failure("The API key could not be updated.", exception.Message));
        }
    }

    [HttpDelete("{id}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Revoke(Guid id, CancellationToken cancellationToken)
    {
        var revoked = await apiKeyService.RevokeAsync(GetAccountId(), id, cancellationToken);
        return revoked ? NoContent() : NotFound(Failure("The API key was not found."));
    }

    private Guid GetAccountId() => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    private ApiResponse<T> OkResponse<T>(string message, T data) =>
        new(true, message, data, [], new { traceId = HttpContext.TraceIdentifier });

    private ApiResponse<object> Failure(string message, params string[] errors) =>
        new(false, message, null, errors, new { traceId = HttpContext.TraceIdentifier });
}
