using System.Threading.RateLimiting;
using FileBeam.Data;
using FileBeam.Security;
using FileBeam.Services;
using FileBeam.Setup;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

var isBootstrap = args.Contains("--bootstrap", StringComparer.Ordinal);
var webArgs = args
    .Where(argument => !string.Equals(argument, "--bootstrap", StringComparison.Ordinal))
    .ToArray();

var builder = WebApplication.CreateBuilder(webArgs);

var connectionString =
    builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException(
        "Connection string 'DefaultConnection' is missing.");

builder.Services.AddDbContext<FileBeamDbContext>(options =>
    options.UseNpgsql(connectionString));

builder.Services.AddScoped<ApiKeyService>();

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
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    options.AddFixedWindowLimiter("api", limiter =>
    {
        limiter.PermitLimit = 60;
        limiter.Window = TimeSpan.FromMinutes(1);
        limiter.QueueLimit = 0;
        limiter.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
    });
});

builder.Services.AddControllers();
builder.Services.AddOpenApi();

builder.Services.AddSingleton<CloudinaryStorage>();

var app = builder.Build();

if (isBootstrap)
{
    await BootstrapCommand.RunAsync(app.Services);
    return;
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.Use(async (context, next) =>
{
    const long maxUploadRequestBytes = 26 * 1024 * 1024;

    var isUploadRequest =
        HttpMethods.IsPost(context.Request.Method) &&
        string.Equals(
            context.Request.Path.Value,
            "/v1/uploads",
            StringComparison.OrdinalIgnoreCase);

    var logger = context.RequestServices
    .GetRequiredService<ILoggerFactory>()
    .CreateLogger("UploadPreflight");

    logger.LogInformation(
        "Upload preflight: path={Path}, contentLength={ContentLength}",
        context.Request.Path,
        context.Request.ContentLength);

    if (isUploadRequest &&
        context.Request.ContentLength is long contentLength &&
        contentLength > maxUploadRequestBytes)
    {
        context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;

        await context.Response.WriteAsJsonAsync(new
        {
            error = "request_too_large",
            message = "The upload request exceeds the 26 MiB limit."
        });

        return;
    }

    await next();
});

app.UseHttpsRedirection();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

await app.RunAsync();