using System.Text.Json;
using FileBeam.Responses;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace FileBeam.Validation;

public static class ApiValidationExtensions
{
    public static IServiceCollection AddApiValidation(this IServiceCollection services)
    {
        services.AddScoped<IRequestValidator, CreateAccountRequestValidator>();
        services.AddScoped<IRequestValidator, CreateApiKeyRequestValidator>();
        services.AddScoped<IRequestValidator, UpdateApiKeyRequestValidator>();
        services.AddScoped<IRequestValidator, DirectUploadRequestValidator>();
        services.AddScoped<RequestValidationFilter>();
        services.Configure<MvcOptions>(options =>
            options.Filters.AddService<RequestValidationFilter>());

        services.Configure<ApiBehaviorOptions>(options =>
        {
            options.InvalidModelStateResponseFactory = context =>
            {
                var errors = context.ModelState
                    .SelectMany(entry => (entry.Value?.Errors ?? [])
                        .Select(error => new ApiError(
                            string.IsNullOrWhiteSpace(entry.Key)
                                ? null
                                : JsonNamingPolicy.CamelCase.ConvertName(entry.Key),
                            string.IsNullOrWhiteSpace(error.ErrorMessage)
                                ? "The submitted value is invalid."
                                : error.ErrorMessage)))
                    .ToArray();

                return new BadRequestObjectResult(new ApiResponse<object>(
                    false,
                    "Validation failed.",
                    null,
                    errors,
                    new { traceId = context.HttpContext.TraceIdentifier }));
            };
        });

        return services;
    }
}
