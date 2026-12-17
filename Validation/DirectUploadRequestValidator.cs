using FileBeam.Contracts.Uploads;
using FileBeam.Responses;

namespace FileBeam.Validation;

public sealed class DirectUploadRequestValidator : RequestValidator<DirectUploadRequest>
{
    public override IReadOnlyList<ApiError> Validate(DirectUploadRequest request)
    {
        var errors = new List<ApiError>();
        var trimmedName = request.FileName?.Trim() ?? string.Empty;

        if (trimmedName.Length == 0)
            errors.Add(new ApiError("fileName", "FileName is required."));
        else if (trimmedName.Length > 500)
            errors.Add(new ApiError("fileName", "FileName must not exceed 500 characters."));

        if (request.ContentType is { Length: > 200 })
            errors.Add(new ApiError("contentType", "ContentType must not exceed 200 characters."));

        return errors;
    }
}
