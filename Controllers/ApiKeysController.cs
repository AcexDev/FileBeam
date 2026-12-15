using System.Security.Claims;
using FileBeam.Contracts.ApiKeys;
using FileBeam.Responses;
using FileBeam.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace FileBeam.Controllers;

[ApiController]
[Route("v1/api-keys")]
[Authorize(Policy = "ApiKeysManage")]
[EnableRateLimiting("api")]
public sealed class ApiKeysController(ApiKeyService apiKeyService) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ApiKeyResponse>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
    {
        var keys = await apiKeyService.ListAsync(GetAccountId(), cancellationToken);
        return Ok(OkResponse(
            "API keys retrieved successfully.",
            keys.Select(ToResponse).ToArray()));
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<ApiKeyResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken)
    {
        var key = await apiKeyService.GetAsync(GetAccountId(), id, cancellationToken);
        return key is null
            ? NotFound(Failure("The API key was not found."))
            : Ok(OkResponse("API key retrieved successfully.", ToResponse(key)));
    }

    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<CreateApiKeyResponse>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Create(CreateApiKeyRequest request, CancellationToken cancellationToken)
    {
        var accountId = GetAccountId();
        var callerScopes = User.FindAll("scope").Select(claim => claim.Value).ToHashSet(StringComparer.Ordinal);
        var requestedScopes = request.Scopes?.Distinct(StringComparer.Ordinal).ToArray() ?? [];

        if (requestedScopes.Any(scope => !callerScopes.Contains(scope)))
            return BadRequest(Failure("Requested scopes are not allowed.", "You can only grant upload scopes that your own key has."));

        var issued = await apiKeyService.CreateAsync(accountId,
            new CreateApiKeyData(request.Label, requestedScopes), cancellationToken);

        var data = new CreateApiKeyResponse(
            issued.Id,
            issued.Secret,
            "Save this key now. Its secret will not be shown again.");
        return StatusCode(StatusCodes.Status201Created,
            OkResponse("API key created successfully.", data));
    }

    [HttpPatch("{id}")]
    [ProducesResponseType(typeof(ApiResponse<ApiKeyResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Update(Guid id, UpdateApiKeyRequest request, CancellationToken cancellationToken)
    {
        if (request.Scopes is not null)
        {
            var callerScopes = User.FindAll("scope").Select(claim => claim.Value).ToHashSet(StringComparer.Ordinal);
            if (request.Scopes.Any(scope => !callerScopes.Contains(scope)))
                return BadRequest(Failure("Scope grant denied.", "You can only assign scopes your key has."));
        }

        try
        {
            var updated = await apiKeyService.UpdateAsync(
                GetAccountId(),
                id,
                new UpdateApiKeyData(request.Label, request.Scopes),
                cancellationToken);
            return updated is null
                ? NotFound(Failure("The API key was not found."))
                : Ok(OkResponse("API key updated successfully.", ToResponse(updated)));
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
        new(false, message, null,
            errors.Select(error => new ApiError(null, error)).ToArray(),
            new { traceId = HttpContext.TraceIdentifier });

    private static ApiKeyResponse ToResponse(ApiKeyDetails key) =>
        new(
            key.Id,
            key.Label,
            key.Prefix,
            key.Scopes,
            key.CreatedAt,
            key.LastUsedAt,
            key.RevokedAt);
}
