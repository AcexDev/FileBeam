using System.Security.Claims;
using System.Threading.RateLimiting;
using System.Text.Json.Nodes;
using FileBeam.Data;
using FileBeam.Responses;
using FileBeam.Security;
using FileBeam.Services;
using FileBeam.Setup;
using FileBeam.Validation;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi;
using Serilog;
using Serilog.Events;

const long maxUploadRequestBytes = 26L * 1024 * 1024;
const long maxBatchUploadRequestBytes = 126L * 1024 * 1024;

var isBootstrap = args.Contains("--bootstrap", StringComparer.Ordinal);
var webArgs = args
    .Where(argument => !string.Equals(argument, "--bootstrap", StringComparison.Ordinal))
    .ToArray();

var builder = WebApplication.CreateBuilder(webArgs);

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

builder.Host.UseSerilog((_, loggerConfiguration) => loggerConfiguration
    .MinimumLevel.Information()
    .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
    .MinimumLevel.Override("Microsoft.EntityFrameworkCore", LogEventLevel.Warning)
    .Enrich.FromLogContext()
    .WriteTo.Console()
    .WriteTo.File(
        path: Path.Combine(builder.Environment.ContentRootPath, "logs", "filebeam-.log"),
        rollingInterval: RollingInterval.Day,
        retainedFileCountLimit: 14,
        shared: true));

var connectionString =
    builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException(
        "Connection string 'DefaultConnection' is missing.");

builder.Services.AddDbContext<FileBeamDbContext>(options =>
    options.UseNpgsql(connectionString));

builder.Services.AddScoped<ApiKeyService>();
builder.Services.AddSingleton<AccountCreationSecretProtector>();

builder.Services
    .AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = ApiKeyAuthenticationHandler.SchemeName;
        options.DefaultChallengeScheme = ApiKeyAuthenticationHandler.SchemeName;
    })
    .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(
        ApiKeyAuthenticationHandler.SchemeName,
        _ => { });

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("UploadsRead", policy =>
        policy.RequireAuthenticatedUser()
            .RequireClaim("scope", "uploads:read"));

    options.AddPolicy("UploadsWrite", policy =>
        policy.RequireAuthenticatedUser()
            .RequireClaim("scope", "uploads:write"));

    options.AddPolicy("ApiKeysManage", policy =>
        policy.RequireAuthenticatedUser()
            .RequireClaim("scope", "keys:manage"));

    options.AddPolicy("BootstrapOwner", policy =>
        policy.RequireAuthenticatedUser()
            .RequireClaim("account_role", "bootstrap_owner"));
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, cancellationToken) =>
    {
        var httpContext = context.HttpContext;
        httpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;

        await httpContext.Response.WriteAsJsonAsync(
            new ApiResponse<object>(
                false,
                "Too many requests. Please try again later.",
                null,
                [],
                new { traceId = httpContext.TraceIdentifier }),
            cancellationToken);
    };

    options.AddPolicy("api", httpContext =>
    {
        var accountId = httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier);
        var partitionKey = !string.IsNullOrWhiteSpace(accountId)
            ? $"account:{accountId}"
            : $"ip:{httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"}";

        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey,
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 60,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst
            });
    });
});

builder.Services.AddControllers();
builder.Services.AddApiValidation();

builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer((document, _, _) =>
    {
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            Description = "Enter your FileBeam API key. Swagger UI adds the Bearer prefix."
        };

        return Task.CompletedTask;
    });

    options.AddOperationTransformer((operation, context, _) =>
    {
        var requiresAuthentication = context.Description.ActionDescriptor.EndpointMetadata
            .OfType<IAuthorizeData>()
            .Any();
        if (requiresAuthentication)
        {
            operation.Security ??= [];
            operation.Security.Add(new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference("Bearer", context.Document)] = []
            });
        }

        if (string.Equals(context.Description.HttpMethod, "POST", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(context.Description.RelativePath?.Trim('/'), "v1/uploads/batch", StringComparison.OrdinalIgnoreCase) &&
            operation.RequestBody?.Content is { } requestContent &&
            requestContent.TryGetValue("multipart/form-data", out var multipartBody))
        {
            multipartBody.Schema = new OpenApiSchema
            {
                Type = JsonSchemaType.Object,
                Properties = new Dictionary<string, IOpenApiSchema>
                {
                    ["files"] = new OpenApiSchema
                    {
                        Type = JsonSchemaType.Array,
                        Description = "Select up to five files.",
                        MaxItems = 5,
                        Items = new OpenApiSchema
                        {
                            Type = JsonSchemaType.String,
                            Format = "binary"
                        }
                    }
                },
                Required = new HashSet<string>(["files"])
            };
        }

        if (operation.Responses is null)
            return Task.CompletedTask;

        foreach (var response in operation.Responses)
        {
            if (response.Value.Content is null)
                continue;

            var isSuccess = response.Key.StartsWith('2');
            foreach (var mediaType in response.Value.Content)
            {
                if (!mediaType.Key.Equals("application/json", StringComparison.OrdinalIgnoreCase))
                    continue;

                mediaType.Value.Example = JsonNode.Parse(isSuccess
                    ? """
                      {
                        "success": true,
                        "message": "Request completed successfully.",
                        "data": {},
                        "errors": [],
                        "meta": null
                      }
                      """
                    : """
                      {
                        "success": false,
                        "message": "The request could not be completed.",
                        "data": null,
                        "errors": [],
                        "meta": null
                      }
                      """);
            }
        }

        return Task.CompletedTask;
    });
});
if (!string.IsNullOrWhiteSpace(builder.Configuration["Cloudinary:CloudName"]) &&
    !string.IsNullOrWhiteSpace(builder.Configuration["Cloudinary:ApiKey"]) &&
    !string.IsNullOrWhiteSpace(builder.Configuration["Cloudinary:ApiSecret"]))
{
    builder.Services.AddSingleton<IFileStorage, CloudinaryStorage>();
}

if (!string.IsNullOrWhiteSpace(builder.Configuration["Backblaze:KeyId"]) &&
    !string.IsNullOrWhiteSpace(builder.Configuration["Backblaze:ApplicationKey"]) &&
    !string.IsNullOrWhiteSpace(builder.Configuration["Backblaze:BucketName"]) &&
    !string.IsNullOrWhiteSpace(builder.Configuration["Backblaze:ServiceUrl"]))
{
    builder.Services.AddSingleton<IFileStorage, BackblazeStorage>();
}

builder.Services.AddSingleton<IFileStorageRouter, FileStorageRouter>();

var app = builder.Build();

// Must run before HTTPS redirection and OpenAPI URL generation behind Render's TLS proxy.
app.UseForwardedHeaders();

if (isBootstrap)
{
    await BootstrapCommand.RunAsync(app.Services);
    return;
}

app.MapOpenApi();
app.UseSwaggerUI(options =>
{
    options.SwaggerEndpoint("/openapi/v1.json", "FileBeam API v1");
    options.RoutePrefix = "swagger";
});

// Outer middleware logs one structured summary per request; never log headers or bodies.
app.Use(async (context, next) =>
{
    var stopwatch = System.Diagnostics.Stopwatch.StartNew();

    try
    {
        await next();
    }
    finally
    {
        stopwatch.Stop();
        var logger = context.RequestServices
            .GetRequiredService<ILoggerFactory>()
            .CreateLogger("Request");

        logger.LogInformation(
            "{Method} {Path} responded {StatusCode} in {ElapsedMs} ms. TraceId: {TraceId}",
            context.Request.Method,
            context.Request.Path,
            context.Response.StatusCode,
            stopwatch.ElapsedMilliseconds,
            context.TraceIdentifier);
    }
});

app.UseExceptionHandler(errorApp =>
{
    errorApp.Run(async context =>
    {
        if (context.Response.HasStarted)
            return;

        var exception = context.Features
            .Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()
            ?.Error;
        var logger = context.RequestServices
            .GetRequiredService<ILoggerFactory>()
            .CreateLogger("UnhandledException");

        if (exception is BadHttpRequestException
            { StatusCode: StatusCodes.Status413PayloadTooLarge })
        {
            var isBatchUpload = context.Request.Path.Equals(
                "/v1/uploads/batch",
                StringComparison.OrdinalIgnoreCase);
            logger.LogWarning(exception,
                "Rejected oversized request body for {Method} {Path}. TraceId: {TraceId}",
                context.Request.Method,
                context.Request.Path,
                context.TraceIdentifier);

            context.Response.Clear();
            context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            await context.Response.WriteAsJsonAsync(new ApiResponse<object>(
                false,
                "The upload request is too large.",
                null,
                [isBatchUpload
                    ? new ApiError("files", "The maximum batch request size is 126 MiB.")
                    : new ApiError("file", "The maximum request size is 26 MiB.")],
                new { traceId = context.TraceIdentifier }));
            return;
        }

        logger.LogError(exception,
            "Unhandled exception processing {Method} {Path}. TraceId: {TraceId}",
            context.Request.Method,
            context.Request.Path,
            context.TraceIdentifier);

        context.Response.Clear();
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await context.Response.WriteAsJsonAsync(new ApiResponse<object>(
            false,
            "An unexpected error occurred.",
            null,
            [],
            new { traceId = context.TraceIdentifier }));
    });
});

app.UseHttpsRedirection();
app.UseRouting();
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

// Run after auth, but before MVC reads multipart form content.
app.Use(async (context, next) =>
{
    var isUploadRequest = HttpMethods.IsPost(context.Request.Method) &&
        context.Request.Path.Equals("/v1/uploads", StringComparison.OrdinalIgnoreCase);
    var isBatchUploadRequest = HttpMethods.IsPost(context.Request.Method) &&
        context.Request.Path.Equals("/v1/uploads/batch", StringComparison.OrdinalIgnoreCase);
    var requestLimit = isBatchUploadRequest
        ? maxBatchUploadRequestBytes
        : maxUploadRequestBytes;

    if ((isUploadRequest || isBatchUploadRequest) &&
        context.Request.ContentLength is long contentLength &&
        contentLength > requestLimit)
    {
        var logger = context.RequestServices
            .GetRequiredService<ILoggerFactory>()
            .CreateLogger("UploadPreflight");
        logger.LogWarning(
            "Rejected oversized upload request. ContentLength: {ContentLength}; TraceId: {TraceId}",
            contentLength,
            context.TraceIdentifier);

        context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
        await context.Response.WriteAsJsonAsync(new ApiResponse<object>(
            false,
            "The upload request is too large.",
            null,
            [isBatchUploadRequest
                ? new ApiError("files", "The maximum batch request size is 126 MiB.")
                : new ApiError("file", "The maximum request size is 26 MiB.")],
            new { traceId = context.TraceIdentifier }));
        return;
    }

    await next();
});

app.UseStatusCodePages(async statusContext =>
{
    var context = statusContext.HttpContext;
    var (message, errors) = context.Response.StatusCode switch
    {
        StatusCodes.Status401Unauthorized =>
            ("Authentication is required.", Array.Empty<ApiError>()),
        StatusCodes.Status403Forbidden =>
            ("You are not authorized to perform this action.", Array.Empty<ApiError>()),
        StatusCodes.Status404NotFound =>
            ("The requested resource was not found.", Array.Empty<ApiError>()),
        StatusCodes.Status429TooManyRequests =>
            ("Too many requests. Please try again later.", Array.Empty<ApiError>()),
        StatusCodes.Status413PayloadTooLarge =>
            ("The upload request is too large.", new[] { new ApiError("file", "The maximum request size is 26 MiB.") }),
        _ =>
            ("The request could not be completed.", Array.Empty<ApiError>())
    };

    await context.Response.WriteAsJsonAsync(new ApiResponse<object>(
        false,
        message,
        null,
        errors,
        new { traceId = context.TraceIdentifier }));
});

app.MapGet("/health", (HttpContext context) =>
        Results.Ok(new ApiResponse<object>(
            true,
            "Service is healthy.",
            new { status = "healthy" },
            [],
            new { traceId = context.TraceIdentifier })))
    .AllowAnonymous()
    .WithName("Health")
    .WithTags("Health")
    .Produces<ApiResponse<object>>(StatusCodes.Status200OK);

app.MapControllers();
await app.RunAsync();
