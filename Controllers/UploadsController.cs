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
    public async Task<IActionResult> Upload(
        [FromForm] IFormFile? file,
        CancellationToken cancellationToken)
    {
        if (file is null)
        {
            return BadRequest(new
            {
                error = "missing_file",
                message = "Send one file in the multipart form field named 'file'."
            });
        }

        if (file.Length == 0)
        {
            return BadRequest(new
            {
                error = "empty_file",
                message = "The uploaded file is empty."
            });
        }

        if (file.Length > MaxFileBytes)
        {
            return StatusCode(StatusCodes.Status413PayloadTooLarge, new
            {
                error = "file_too_large",
                message = "The file exceeds the 25 MiB limit."
            });
        }

        var accountIdValue = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(accountIdValue, out var accountId))
        {
            return Unauthorized();
        }

        Guid? apiKeyId = Guid.TryParse(
            User.FindFirstValue("api_key_id"),
            out var parsedApiKeyId)
                ? parsedApiKeyId
                : null;

        var originalFileName = Path.GetFileName(
            file.FileName.Replace('\\', '/'));

        if (string.IsNullOrWhiteSpace(originalFileName))
        {
            originalFileName = "upload";
        }

        if (originalFileName.Length > 500)
        {
            originalFileName = originalFileName[..500];
        }

        StoredCloudinaryAsset asset;

        try
        {
            asset = await cloudinary.UploadAsync(
                file,
                accountId,
                cancellationToken);
        }
        catch (CloudinaryUploadException exception)
        {
            logger.LogWarning(exception, "Cloudinary upload failed.");

            return StatusCode(StatusCodes.Status502BadGateway, new
            {
                error = "storage_upload_failed",
                message = "Cloudinary could not store the file."
            });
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

        var response = ToResponse(upload);

        return CreatedAtAction(
            nameof(GetById),
            new { id = upload.Id },
            response);
    }

    [HttpGet]
    [Authorize(Policy = "UploadsRead")]
    public async Task<IActionResult> List(
        [FromQuery] int limit = 25,
        [FromQuery] int offset = 0,
        CancellationToken cancellationToken = default)
    {
        var accountIdValue = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(accountIdValue, out var accountId))
        {
            return Unauthorized();
        }

        limit = Math.Clamp(limit, 1, 100);
        offset = Math.Max(offset, 0);

        var uploads = await db.Uploads
            .AsNoTracking()
            .Where(upload => upload.AccountId == accountId)
            .OrderByDescending(upload => upload.CreatedAt)
            .ThenByDescending(upload => upload.Id)
            .Skip(offset)
            .Take(limit)
            .ToListAsync(cancellationToken);

        return Ok(new
        {
            uploads = uploads.Select(ToResponse),
            pagination = new { limit, offset }
        });
    }

    [HttpGet("{id:guid}")]
    [Authorize(Policy = "UploadsRead")]
    public async Task<IActionResult> GetById(
        Guid id,
        CancellationToken cancellationToken)
    {
        var accountIdValue = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(accountIdValue, out var accountId))
        {
            return Unauthorized();
        }

        var upload = await db.Uploads
            .AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.Id == id && item.AccountId == accountId,
                cancellationToken);

        if (upload is null)
        {
            return NotFound();
        }

        return Ok(ToResponse(upload));
    }

    private static UploadResponse ToResponse(UploadRecord upload) =>
        new(
            upload.Id,
            upload.SecureUrl,
            upload.OriginalFileName,
            upload.ContentType,
            upload.ResourceType,
            upload.Format,
            upload.Bytes,
            upload.CreatedAt);
}

public sealed record UploadResponse(
    Guid Id,
    string Url,
    string FileName,
    string? ContentType,
    string ResourceType,
    string? Format,
    long Bytes,
    DateTimeOffset CreatedAt);