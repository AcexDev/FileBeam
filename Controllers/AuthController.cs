using System.Security.Claims;
using FileBeam.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace FileBeam.Controllers;

[ApiController]
[Route("v1/auth")]
[EnableRateLimiting("api")]
public sealed class AuthController : ControllerBase
{
    [HttpGet("whoami")]
    [Authorize]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    public IActionResult WhoAmI()
    {
        var data = new
        {
            authenticated = true,
            accountId = User.FindFirstValue(ClaimTypes.NameIdentifier),
            apiKeyId = User.FindFirstValue("api_key_id"),
            scopes = User.FindAll("scope").Select(claim => claim.Value)
        };

        return Ok(new ApiResponse<object>(
            true, "Authentication verified.", data, [],
            new { traceId = HttpContext.TraceIdentifier }));
    }
}
