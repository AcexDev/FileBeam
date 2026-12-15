using FileBeam.Responses;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace FileBeam.Validation;

public sealed class RequestValidationFilter(
    IEnumerable<IRequestValidator> validators) : IAsyncActionFilter
{
    private readonly IReadOnlyDictionary<Type, IRequestValidator> _validators =
        validators.ToDictionary(validator => validator.RequestType);

    public async Task OnActionExecutionAsync(
        ActionExecutingContext context,
        ActionExecutionDelegate next)
    {
        var errors = new List<ApiError>();

        foreach (var argument in context.ActionArguments.Values)
        {
            if (argument is null || !_validators.TryGetValue(argument.GetType(), out var validator))
                continue;

            errors.AddRange(validator.Validate(argument));
        }

        if (errors.Count > 0)
        {
            context.Result = new BadRequestObjectResult(new ApiResponse<object>(
                false,
                "Validation failed.",
                null,
                errors,
                new { traceId = context.HttpContext.TraceIdentifier }));
            return;
        }

        await next();
    }
}
