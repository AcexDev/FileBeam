using System.Security.Claims;
using FileBeam.Contracts.Auth;
using FileBeam.Responses;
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
    [ProducesResponseType(typeof(ApiResponse<WhoAmIResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    public IActionResult WhoAmI()
    {
        var data = new WhoAmIResponse(
            true,
            User.FindFirstValue(ClaimTypes.NameIdentifier),
            User.FindFirstValue("api_key_id"),
            User.FindAll("scope").Select(claim => claim.Value).ToArray());

        return Ok(new ApiResponse<WhoAmIResponse>(
            true, "Authentication verified.", data, [],
            new { traceId = HttpContext.TraceIdentifier }));
    }
}
