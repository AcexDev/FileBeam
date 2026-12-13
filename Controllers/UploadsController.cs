using System.Security.Claims;
using FileBeam.Data;
using FileBeam.Models;
using FileBeam.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;

namespace FileBeam.Controllers;

[ApiController]
[Route("v1/uploads")]
[EnableRateLimiting("api")]
public sealed class UploadsController(
    FileBeamDbContext db,
    CloudinaryStorage cloudinary,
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

    [HttpPost("preflight")]
    [Authorize(Policy = "UploadsWrite")]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(ApiResponse<UploadPreflightResult>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status413PayloadTooLarge)]
    public IActionResult Preflight([FromBody] UploadPreflightRequest? request)
    {
        if (request?.Files is null || request.Files.Count == 0)
            return BadRequest(Failure("At least one file is required for preflight."));
        if (request.Files.Count > MaxBatchFiles)
            return BadRequest(Failure($"Preflight accepts at most {MaxBatchFiles} files."));

        var items = request.Files.Select(file =>
        {
            var isVideo = IsVideo(file.FileName, file.ContentType);
            var maximumBytes = isVideo ? MaxVideoFileBytes : MaxNonVideoFileBytes;
            return new UploadPreflightItem(
                NormalizeFileName(file.FileName),
                file.SizeBytes,
                isVideo ? "video" : "non-video",
                maximumBytes,
                file.SizeBytes > 0 && file.SizeBytes <= maximumBytes);
        }).ToArray();

        var rejected = items.Where(item => !item.Accepted).ToArray();
        if (rejected.Length > 0)
        {
            var errors = rejected.Select(item => item.SizeBytes <= 0
                ? $"{item.FileName}: file size must be greater than zero."
                : $"{item.FileName}: {FormatMiB(item.SizeBytes)} exceeds the {FormatMiB(item.MaximumBytes)} limit for {item.FileCategory} files.")
                .ToArray();
            return StatusCode(StatusCodes.Status413PayloadTooLarge,
                Failure("One or more files exceed the upload size limit.", errors));
        }

        return Ok(Success("All files passed the upload size preflight.",
            new UploadPreflightResult(items)));
    }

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
        [FromForm] IFormFile? file,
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
        catch (CloudinaryUploadException exception)
        {
            logger.LogWarning(
                exception,
                "Cloudinary rejected upload for account {AccountId}, size {FileSize}. TraceId: {TraceId}",
                accountId,
                file.Length,
                HttpContext.TraceIdentifier);

            return exception.IsFileSizeLimit
                ? StatusCode(StatusCodes.Status413PayloadTooLarge,
                    Failure("Cloudinary's file-size limit was exceeded.", exception.Message))
                : StatusCode(StatusCodes.Status502BadGateway,
                    Failure("Cloudinary could not store the file."));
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
        [FromForm] List<IFormFile>? files,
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
            catch (CloudinaryUploadException exception)
            {
                logger.LogWarning(exception,
                    "Cloudinary batch upload failed for account {AccountId}, size {FileSize}. TraceId: {TraceId}",
                    accountId, file.Length, HttpContext.TraceIdentifier);
                results.Add(new BatchUploadItemResult(
                    NormalizeFileName(file.FileName), false,
                    exception.IsFileSizeLimit
                        ? "Cloudinary rejected this file because it exceeds its file-size limit."
                        : "Cloudinary could not store this file.",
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
            .Where(upload => upload.AccountId == accountId)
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
    public async Task<IActionResult> GetById(Guid id, CancellationToken cancellationToken)
    {
        if (!TryGetIdentity(out var accountId, out _))
            return Unauthorized(Failure("Authentication is required."));

        var upload = await db.Uploads
            .AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.Id == id && item.AccountId == accountId,
                cancellationToken);

        return upload is null
            ? NotFound(Failure("The requested upload was not found."))
            : Ok(Success("Upload retrieved successfully.", ToResponse(upload)));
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
        var asset = await cloudinary.UploadAsync(file, accountId, cancellationToken);
        var upload = new UploadRecord
        {
            AccountId = accountId,
            ApiKeyId = apiKeyId,
            CloudinaryAssetId = asset.AssetId,
            CloudinaryPublicId = asset.PublicId,
            SecureUrl = asset.SecureUrl,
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
        new(false, message, null, errors, new { traceId = HttpContext.TraceIdentifier });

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

public sealed record BatchUploadItemResult(
    string FileName,
    bool Success,
    string Message,
    UploadResponse? Upload);

public sealed record BatchUploadResult(
    int Total,
    int Succeeded,
    int Failed,
    IReadOnlyList<BatchUploadItemResult> Results);

public sealed record UploadPreflightRequest(
    [Required, MinLength(1)] IReadOnlyList<UploadPreflightFile>? Files);

public sealed record UploadPreflightFile(
    [Required] string FileName,
    [Required] string ContentType,
    [Range(1, long.MaxValue)] long SizeBytes);

public sealed record UploadPreflightItem(
    string FileName,
    long SizeBytes,
    string FileCategory,
    long MaximumBytes,
    bool Accepted);

public sealed record UploadPreflightResult(
    IReadOnlyList<UploadPreflightItem> Files);
