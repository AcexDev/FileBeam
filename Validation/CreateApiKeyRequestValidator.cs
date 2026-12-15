using FileBeam.Contracts.ApiKeys;
using FileBeam.Responses;

namespace FileBeam.Validation;

public sealed class CreateApiKeyRequestValidator : RequestValidator<CreateApiKeyRequest>
{
    private static readonly HashSet<string> SupportedScopes =
        ["uploads:read", "uploads:write"];

    public override IReadOnlyList<ApiError> Validate(CreateApiKeyRequest request)
    {
        var errors = new List<ApiError>();
        var labelLength = request.Label?.Trim().Length ?? 0;

        if (labelLength is < 1 or > 200)
            errors.Add(new ApiError("label", "Label must contain between 1 and 200 characters."));

        if (request.Scopes is null || request.Scopes.Length == 0)
            errors.Add(new ApiError("scopes", "At least one scope is required."));
        else if (request.Scopes.Any(scope =>
                     string.IsNullOrWhiteSpace(scope) || !SupportedScopes.Contains(scope)))
            errors.Add(new ApiError("scopes", "One or more scopes are not supported."));

        return errors;
    }
}
