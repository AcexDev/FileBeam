using FileBeam.Contracts.Accounts;
using FileBeam.Responses;

namespace FileBeam.Validation;

public sealed class CreateAccountRequestValidator : RequestValidator<CreateAccountRequest>
{
    public override IReadOnlyList<ApiError> Validate(CreateAccountRequest request)
    {
        var nameLength = request.Name?.Trim().Length ?? 0;
        return nameLength is < 1 or > 200
            ? [new ApiError("name", "Name must contain between 1 and 200 characters.")]
            : [];
    }
}
