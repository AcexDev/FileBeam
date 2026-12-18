using System.Security.Claims;
using FileBeam.Contracts.Uploads;
using FileBeam.Data;
using FileBeam.Models;
using FileBeam.Responses;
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
    IFileStorageRouter fileStorage,
    ILogger<UploadsController> logger) : ControllerBase
{
    private const long MaxNonVideoFileBytes = 10 * 1024 * 1024;
    private const long MaxVideoFileBytes = 25 * 1024 * 1024;
    private const long MaxRequestBytes = 26 * 1024 * 1024;
    private const long MaxBatchRequestBytes = 126 * 1024 * 1024;
    private const int MaxBatchFiles = 5;

    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".3g2", ".3gp", ".asf", ".avi", ".flv", ".m2ts", ".m4v", ".mkv",
        ".mov", ".mp4", ".mpe", ".mpeg", ".mpg", ".mts", ".ogv", ".ts",
        ".vob", ".webm", ".wmv"
    };

    [HttpPost]
    [Authorize(Policy = "UploadsWrite")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestBytes)]
    [ProducesResponseType(typeof(ApiResponse<UploadResponse>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status502BadGateway)]
    public async Task<IActionResult> Upload(
        IFormFile? file,
        CancellationToken cancellationToken)
    {
        if (file is null)
        {
            return BadRequest(Failure(
                "A file is required.",
                "Send one file in the multipart form field named 'file'."));
        }

        if (file.Length == 0)
            return BadRequest(Failure("The uploaded file is empty."));

        var maxFileBytes = GetMaxFileBytes(file.FileName, file.ContentType);
        if (file.Length > maxFileBytes)
        {
            return StatusCode(
                StatusCodes.Status413PayloadTooLarge,
                Failure("The file is too large.",
                    $"The maximum size for this {(IsVideo(file.FileName, file.ContentType) ? "video" : "non-video")} file is {FormatMiB(maxFileBytes)}."));
        }

        if (!TryGetIdentity(out var accountId, out var apiKeyId))
            return Unauthorized(Failure("Authentication is required."));

        UploadRecord upload;
        try
        {
            upload = await UploadOneAsync(file, accountId, apiKeyId, cancellationToken);
        }
        catch (FileStorageException exception)
        {
            logger.LogWarning(
                exception,
                "File storage rejected upload for account {AccountId}, size {FileSize}. TraceId: {TraceId}",
                accountId,
                file.Length,
                HttpContext.TraceIdentifier);

            return exception.IsFileSizeLimit
                ? StatusCode(StatusCodes.Status413PayloadTooLarge,
                    Failure("The storage provider's file-size limit was exceeded.", exception.Message))
                : StatusCode(StatusCodes.Status502BadGateway,
                    Failure("The storage provider could not store the file."));
        }

        return CreatedAtAction(
            nameof(GetById),
            new { id = upload.Id },
            Success("File uploaded successfully.", ToResponse(upload)));
    }

    [HttpPost("batch")]
    [Authorize(Policy = "UploadsWrite")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxBatchRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxBatchRequestBytes)]
    [ProducesResponseType(typeof(ApiResponse<BatchUploadResult>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status413PayloadTooLarge)]
    public async Task<IActionResult> UploadBatch(
        List<IFormFile>? files,
        CancellationToken cancellationToken)
    {
        if (files is null || files.Count == 0)
            return BadRequest(Failure("At least one file is required."));
        if (files.Count > MaxBatchFiles)
            return BadRequest(Failure($"A batch can contain at most {MaxBatchFiles} files."));
        if (!TryGetIdentity(out var accountId, out var apiKeyId))
            return Unauthorized(Failure("Authentication is required."));

        var results = new List<BatchUploadItemResult>(files.Count);
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (file.Length == 0)
            {
                results.Add(new BatchUploadItemResult(
                    NormalizeFileName(file.FileName), false, "The file is empty.", null));
                continue;
            }

            var maxFileBytes = GetMaxFileBytes(file.FileName, file.ContentType);
            if (file.Length > maxFileBytes)
            {
                results.Add(new BatchUploadItemResult(
                    NormalizeFileName(file.FileName), false,
                    $"The file exceeds the {FormatMiB(maxFileBytes)} per-file limit for {(IsVideo(file.FileName, file.ContentType) ? "video" : "non-video")} files.", null));
                continue;
            }

            try
            {
                var upload = await UploadOneAsync(file, accountId, apiKeyId, cancellationToken);
                results.Add(new BatchUploadItemResult(
                    upload.OriginalFileName, true, "File uploaded successfully.", ToResponse(upload)));
            }
            catch (FileStorageException exception)
            {
                logger.LogWarning(exception,
                    "File storage batch upload failed for account {AccountId}, size {FileSize}. TraceId: {TraceId}",
                    accountId, file.Length, HttpContext.TraceIdentifier);
                results.Add(new BatchUploadItemResult(
                    NormalizeFileName(file.FileName), false,
                    exception.IsFileSizeLimit
                        ? "The file exceeds the storage provider's file-size limit."
                        : "The storage provider could not store this file.",
                    null));
            }
        }

        var result = new BatchUploadResult(
            results.Count,
            results.Count(item => item.Success),
            results.Count(item => !item.Success),
            results);

        return Ok(Success("Batch upload processing completed.", result));
    }

    [HttpPost("direct")]
    [Authorize(Policy = "UploadsWrite")]
    [ProducesResponseType(typeof(ApiResponse<DirectUploadResponse>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> InitDirectUpload(
        DirectUploadRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetIdentity(out var accountId, out var apiKeyId))
            return Unauthorized(Failure("Authentication is required."));

        var plan = fileStorage.CreateDirectUpload(
            request.FileName,
            request.ContentType,
            accountId);

        var upload = new UploadRecord
        {
            AccountId = accountId,
            ApiKeyId = apiKeyId,
            StorageProvider = plan.Provider,
            StorageObjectId = plan.ObjectId,
            StorageKey = plan.ObjectKey,
            Url = plan.Url,
            OriginalFileName = NormalizeFileName(request.FileName),
            ContentType = string.IsNullOrWhiteSpace(request.ContentType) ? null : request.ContentType.Trim(),
            ResourceType = plan.ResourceType,
            Format = plan.Format,
            Bytes = 0,
            Status = "pending",
            DirectUploadExpiresAt = plan.ExpiresAt,
            CreatedAt = DateTimeOffset.UtcNow
        };

        db.Uploads.Add(upload);
        await db.SaveChangesAsync(cancellationToken);

        var response = new DirectUploadResponse(
            upload.Id,
            plan.Method,
            plan.UploadUrl,
            plan.Headers,
            plan.FormFields,
            plan.ExpiresAt);

        return CreatedAtAction(
            nameof(GetById),
            new { id = upload.Id },
            Success("Direct upload initialized.", response));
    }

    [HttpGet]
    [Authorize(Policy = "UploadsRead")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<UploadResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(
        [FromQuery] int limit = 25,
        [FromQuery] int offset = 0,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetIdentity(out var accountId, out _))
            return Unauthorized(Failure("Authentication is required."));

        limit = Math.Clamp(limit, 1, 100);
        offset = Math.Max(offset, 0);

        var uploads = await db.Uploads
            .AsNoTracking()
            .Where(upload => upload.AccountId == accountId && upload.Status == "ready")
            .OrderByDescending(upload => upload.CreatedAt)
            .ThenByDescending(upload => upload.Id)
            .Skip(offset)
            .Take(limit)
            .ToListAsync(cancellationToken);

        return Ok(new ApiResponse<IReadOnlyList<UploadResponse>>(
            true,
            "Uploads retrieved successfully.",
            uploads.Select(ToResponse).ToArray(),
            [],
            new { limit, offset }));
    }

    [HttpGet("{id:guid}")]
    [Authorize(Policy = "UploadsRead")]
    [ProducesResponseType(typeof(ApiResponse<UploadResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> GetById(Guid id, CancellationToken cancellationToken)
    {
        if (!TryGetIdentity(out var accountId, out _))
            return Unauthorized(Failure("Authentication is required."));

        var upload = await db.Uploads
            .FirstOrDefaultAsync(
                item => item.Id == id && item.AccountId == accountId,
                cancellationToken);

        if (upload is null)
            return NotFound(Failure("The requested upload was not found."));

        if (upload.Status == "pending")
            return Conflict(Failure(
                "The direct upload has not been completed.",
                "Upload the file to the signed URL, then call POST /v1/uploads/{id}/complete."));

        return Ok(Success("Upload retrieved successfully.", ToResponse(upload)));
    }

    [HttpPost("{id:guid}/complete")]
    [Authorize(Policy = "UploadsWrite")]
    [ProducesResponseType(typeof(ApiResponse<UploadResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status502BadGateway)]
    public async Task<IActionResult> CompleteDirectUpload(Guid id, CancellationToken cancellationToken)
    {
        if (!TryGetIdentity(out var accountId, out _))
            return Unauthorized(Failure("Authentication is required."));

        var upload = await db.Uploads
            .FirstOrDefaultAsync(
                item => item.Id == id && item.AccountId == accountId,
                cancellationToken);

        if (upload is null)
            return NotFound(Failure("The requested upload was not found."));

        if (upload.Status == "ready")
            return Ok(Success("Upload completed successfully.", ToResponse(upload)));

        VerifiedStoredFile? verified;
        try
        {
            verified = await fileStorage.VerifyDirectUploadAsync(
                upload.StorageProvider,
                upload.StorageKey,
                upload.ResourceType,
                cancellationToken);
        }
        catch (FileStorageException exception)
        {
            logger.LogWarning(
                exception,
                "Failed to verify pending direct upload {UploadId} for account {AccountId}. TraceId: {TraceId}",
                upload.Id,
                accountId,
                HttpContext.TraceIdentifier);

            return StatusCode(
                StatusCodes.Status502BadGateway,
                Failure("The storage provider could not verify this upload."));
        }

        if (verified is null)
        {
            if (upload.DirectUploadExpiresAt is { } expiresAt &&
                expiresAt <= DateTimeOffset.UtcNow)
            {
                db.Uploads.Remove(upload);
                await db.SaveChangesAsync(cancellationToken);
                return NotFound(Failure("The requested upload was not found."));
            }

            return Conflict(Failure(
                "The direct upload has not been completed yet.",
                "Upload the file to the signed URL before completing this upload."));
        }

        upload.Status = "ready";
        upload.Bytes = verified.Bytes;
        upload.DirectUploadExpiresAt = null;
        if (!string.IsNullOrWhiteSpace(verified.ContentType))
            upload.ContentType = verified.ContentType;

        await db.SaveChangesAsync(cancellationToken);
        return Ok(Success("Upload completed successfully.", ToResponse(upload)));
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = "UploadsWrite")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status502BadGateway)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        if (!TryGetIdentity(out var accountId, out _))
            return Unauthorized(Failure("Authentication is required."));

        var upload = await db.Uploads
            .FirstOrDefaultAsync(
                item => item.Id == id && item.AccountId == accountId,
                cancellationToken);

        if (upload is null)
            return NotFound(Failure("The requested upload was not found."));

        try
        {
            await fileStorage.DeleteAsync(upload.StorageProvider, upload.StorageKey, upload.ResourceType, cancellationToken);
        }
        catch (FileStorageException exception)
        {
            logger.LogWarning(
                exception,
                "File storage failed to delete upload {UploadId} for account {AccountId}. TraceId: {TraceId}",
                upload.Id,
                accountId,
                HttpContext.TraceIdentifier);

            return StatusCode(
                StatusCodes.Status502BadGateway,
                Failure("The storage provider could not delete the file."));
        }

        db.Uploads.Remove(upload);
        await db.SaveChangesAsync(cancellationToken);

        return NoContent();
    }

    private bool TryGetIdentity(out Guid accountId, out Guid? apiKeyId)
    {
        apiKeyId = Guid.TryParse(User.FindFirstValue("api_key_id"), out var parsedKeyId)
            ? parsedKeyId
            : null;

        return Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out accountId);
    }

    private async Task<UploadRecord> UploadOneAsync(
        IFormFile file,
        Guid accountId,
        Guid? apiKeyId,
        CancellationToken cancellationToken)
    {
        var asset = await fileStorage.UploadAsync(file, accountId, cancellationToken);
        var upload = new UploadRecord
        {
            AccountId = accountId,
            ApiKeyId = apiKeyId,
            StorageProvider = asset.Provider,
            StorageObjectId = asset.ObjectId,
            StorageKey = asset.ObjectKey,
            Url = asset.Url,
            OriginalFileName = NormalizeFileName(file.FileName),
            ContentType = file.ContentType,
            ResourceType = asset.ResourceType,
            Format = asset.Format,
            Bytes = asset.Bytes,
            CreatedAt = DateTimeOffset.UtcNow
        };

        db.Uploads.Add(upload);
        await db.SaveChangesAsync(cancellationToken);
        return upload;
    }

    private ApiResponse<T> Success<T>(string message, T data) =>
        new(true, message, data, [], new { traceId = HttpContext.TraceIdentifier });

    private ApiResponse<object> Failure(string message, params string[] errors) =>
        new(false, message, null,
            errors.Select(error => new ApiError(null, error)).ToArray(),
            new { traceId = HttpContext.TraceIdentifier });

    private static string NormalizeFileName(string? value)
    {
        var fileName = Path.GetFileName((value ?? string.Empty).Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(fileName))
            fileName = "upload";

        return fileName.Length > 500 ? fileName[..500] : fileName;
    }

    private static bool IsVideo(string? fileName, string? contentType) =>
        (contentType?.StartsWith("video/", StringComparison.OrdinalIgnoreCase) ?? false) ||
        VideoExtensions.Contains(Path.GetExtension((fileName ?? string.Empty).Replace('\\', '/')));

    private static long GetMaxFileBytes(string? fileName, string? contentType) =>
        IsVideo(fileName, contentType) ? MaxVideoFileBytes : MaxNonVideoFileBytes;

    private static string FormatMiB(long bytes) =>
        $"{bytes / (1024 * 1024)} MiB";

    private UploadResponse ToResponse(UploadRecord upload) =>
        new(
            upload.Id,
            fileStorage.GetDownloadUrl(upload.StorageProvider, upload.StorageKey, upload.Url),
            upload.OriginalFileName,
            upload.ContentType,
            upload.ResourceType,
            upload.Format,
            upload.Bytes,
            upload.CreatedAt);
}
