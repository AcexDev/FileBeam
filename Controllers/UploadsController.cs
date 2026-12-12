using System.Security.Claims;
using FileBeam.Data;
using FileBeam.Models;
using FileBeam.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace FileBeam.Controllers;

[ApiController]
[Route("v1/uploads")]
[EnableRateLimiting("api")]
public sealed class UploadsController(
    FileBeamDbContext db,
    CloudinaryStorage cloudinary,
    ILogger<UploadsController> logger) : ControllerBase
{
    private const long MaxFileBytes = 25 * 1024 * 1024;
    private const long MaxRequestBytes = 26 * 1024 * 1024;

    [HttpPost]
    [Authorize(Policy = "UploadsWrite")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestBytes)]
    [ProducesResponseType(typeof(ApiResponse<UploadResponse>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status502BadGateway)]
    public async Task<IActionResult> Upload([FromForm] IFormFile? file, CancellationToken cancellationToken)
    {
        if (file is null)
            return BadRequest(Failure("A file is required.", "Send one file in the multipart form field named 'file'."));
        if (file.Length == 0)
            return BadRequest(Failure("The uploaded file is empty."));
        if (file.Length > MaxFileBytes)
            return StatusCode(StatusCodes.Status413PayloadTooLarge,
                Failure("The file is too large.", "The maximum file size is 25 MiB."));

        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var accountId))
            return Unauthorized(Failure("Authentication is required."));

        Guid? apiKeyId = Guid.TryParse(User.FindFirstValue("api_key_id"), out var parsedApiKeyId)
            ? parsedApiKeyId
            : null;

        var originalFileName = Path.GetFileName(file.FileName.Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(originalFileName)) originalFileName = "upload";
        if (originalFileName.Length > 500) originalFileName = originalFileName[..500];

        StoredCloudinaryAsset asset;
        try
        {
            asset = await cloudinary.UploadAsync(file, accountId, cancellationToken);
        }
        catch (CloudinaryUploadException exception)
        {
            logger.LogWarning(exception,
                "Cloudinary upload failed for account {AccountId}, file size {FileSize} bytes. TraceId: {TraceId}",
                accountId, file.Length, HttpContext.TraceIdentifier);
            return StatusCode(StatusCodes.Status502BadGateway,
                Failure("The file could not be stored."));
        }

        var upload = new UploadRecord
        {
            AccountId = accountId,
            ApiKeyId = apiKeyId,
            CloudinaryAssetId = asset.AssetId,
            CloudinaryPublicId = asset.PublicId,
            SecureUrl = asset.SecureUrl,
            OriginalFileName = originalFileName,
            ContentType = file.ContentType,
            ResourceType = asset.ResourceType,
            Format = asset.Format,
            Bytes = asset.Bytes,
            CreatedAt = DateTimeOffset.UtcNow
        };

        db.Uploads.Add(upload);
        await db.SaveChangesAsync(cancellationToken);

        return CreatedAtAction(nameof(GetById), new { id = upload.Id },
            Success("File uploaded successfully.", ToResponse(upload)));
    }

    [HttpGet]
    [Authorize(Policy = "UploadsRead")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<UploadResponse>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> List([FromQuery] int limit = 25, [FromQuery] int offset = 0,
        CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var accountId))
            return Unauthorized(Failure("Authentication is required."));

        limit = Math.Clamp(limit, 1, 100);
        offset = Math.Max(offset, 0);

        var uploads = await db.Uploads.AsNoTracking()
            .Where(upload => upload.AccountId == accountId)
            .OrderByDescending(upload => upload.CreatedAt)
            .ThenByDescending(upload => upload.Id)
            .Skip(offset).Take(limit).ToListAsync(cancellationToken);

        return Ok(new ApiResponse<IReadOnlyList<UploadResponse>>(
            true, "Uploads retrieved successfully.", uploads.Select(ToResponse).ToArray(), [],
            new { limit, offset }));
    }

    [HttpGet("{id:guid}")]
    [Authorize(Policy = "UploadsRead")]
    [ProducesResponseType(typeof(ApiResponse<UploadResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(Guid id, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var accountId))
            return Unauthorized(Failure("Authentication is required."));

        var upload = await db.Uploads.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == id && item.AccountId == accountId, cancellationToken);
        if (upload is null)
            return NotFound(Failure("The requested upload was not found."));

        return Ok(Success("Upload retrieved successfully.", ToResponse(upload)));
    }

    private ApiResponse<T> Success<T>(string message, T data) =>
        new(true, message, data, [], new { traceId = HttpContext.TraceIdentifier });

    private ApiResponse<object> Failure(string message, params string[] errors) =>
        new(false, message, null, errors, new { traceId = HttpContext.TraceIdentifier });

    private static UploadResponse ToResponse(UploadRecord upload) =>
        new(upload.Id, upload.SecureUrl, upload.OriginalFileName, upload.ContentType,
            upload.ResourceType, upload.Format, upload.Bytes, upload.CreatedAt);
}

public sealed record UploadResponse(Guid Id, string Url, string FileName, string? ContentType,
    string ResourceType, string? Format, long Bytes, DateTimeOffset CreatedAt);
