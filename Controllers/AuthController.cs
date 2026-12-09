using System.Security.Claims;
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
    public IActionResult WhoAmI()
    {
        return Ok(new
        {
            authenticated = true,
            accountId = User.FindFirstValue(ClaimTypes.NameIdentifier),
            apiKeyId = User.FindFirstValue("api_key_id"),
            scopes = User.FindAll("scope").Select(claim => claim.Value)
        });
    }
}