using FileBeam.Contracts.ApiKeys;
using FileBeam.Responses;

namespace FileBeam.Validation;

public sealed class UpdateApiKeyRequestValidator : RequestValidator<UpdateApiKeyRequest>
{
    private static readonly HashSet<string> SupportedScopes =
        ["uploads:read", "uploads:write", "keys:manage"];

    public override IReadOnlyList<ApiError> Validate(UpdateApiKeyRequest request)
    {
        var errors = new List<ApiError>();

        if (request.Label is null && request.Scopes is null)
            errors.Add(new ApiError(null, "Provide a label, scopes, or both."));

        if (request.Label is not null &&
            request.Label.Trim().Length is < 1 or > 200)
        {
            errors.Add(new ApiError("label", "Label must contain between 1 and 200 characters."));
        }

        if (request.Scopes is { Length: 0 })
            errors.Add(new ApiError("scopes", "At least one scope is required."));
        else if (request.Scopes is not null &&
                 request.Scopes.Any(scope =>
                     string.IsNullOrWhiteSpace(scope) || !SupportedScopes.Contains(scope)))
        {
            errors.Add(new ApiError("scopes", "One or more scopes are not supported."));
        }

        return errors;
    }
}
