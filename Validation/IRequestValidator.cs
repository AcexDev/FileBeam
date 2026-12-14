using FileBeam.Responses;

namespace FileBeam.Validation;

public interface IRequestValidator
{
    Type RequestType { get; }

    IReadOnlyList<ApiError> Validate(object request);
}

public interface IRequestValidator<in TRequest> : IRequestValidator
{
    IReadOnlyList<ApiError> Validate(TRequest request);
}

public abstract class RequestValidator<TRequest> : IRequestValidator<TRequest>
{
    public Type RequestType => typeof(TRequest);

    public abstract IReadOnlyList<ApiError> Validate(TRequest request);

    IReadOnlyList<ApiError> IRequestValidator.Validate(object request) =>
        Validate((TRequest)request);
}
