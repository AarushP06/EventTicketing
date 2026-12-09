using EventTicketing.Shared;

namespace EventTicketing.Api.Services;

public enum FailureKind
{
    Validation, // 400
    NotFound,   // 404
    Conflict,   // 409
    Forbidden   // 403
}

/// <summary>Outcome of a business operation: a value, or an ApiError plus the kind of failure.</summary>
public class ServiceResult<T>
{
    public T? Value { get; private init; }
    public ApiError? Error { get; private init; }
    public FailureKind Kind { get; private init; }
    public bool Succeeded => Error is null;

    public static ServiceResult<T> Ok(T value) => new() { Value = value };

    public static ServiceResult<T> Fail(FailureKind kind, string code, string message) =>
        new() { Kind = kind, Error = new ApiError(code, message) };

    public static ServiceResult<T> Invalid(string message) =>
        Fail(FailureKind.Validation, ApiErrorCodes.Validation, message);

    public static ServiceResult<T> NotFound(string message = "That event no longer exists.") =>
        Fail(FailureKind.NotFound, ApiErrorCodes.NotFound, message);
}
