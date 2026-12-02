using ratisparapi.Core.Constants;

namespace ratisparapi.Core.Exceptions;

/// <summary>Base for expected, client-facing failures. Mapped to Problem Details by the API layer.</summary>
public abstract class AppException(string message, string code, int statusCode) : Exception(message)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
}

public sealed class NotFoundException(string message = "The requested resource was not found.", string code = ErrorCodes.NotFound)
    : AppException(message, code, 404);

public sealed class ForbiddenException(string message = "You cannot access this resource.", string code = ErrorCodes.AccessDenied)
    : AppException(message, code, 403);

public sealed class UnauthorizedException(string message = "Authentication is required.", string code = ErrorCodes.Unauthorized)
    : AppException(message, code, 401);

public sealed class ConflictException(string message, string code = ErrorCodes.Conflict)
    : AppException(message, code, 409);

/// <summary>Request is well-formed but violates a business rule (HTTP 422).</summary>
public sealed class BusinessRuleException(string message, string code)
    : AppException(message, code, 422);

public sealed class LimitReachedException(string message, string code = ErrorCodes.LimitReached)
    : AppException(message, code, 429);

public sealed class PayloadTooLargeException(string message, string code = ErrorCodes.MediaTooLarge)
    : AppException(message, code, 413);

public sealed class UnsupportedMediaException(string message, string code = ErrorCodes.MediaUnsupported)
    : AppException(message, code, 415);

public sealed class ServiceUnavailableException(string message, string code = ErrorCodes.ServiceUnavailable)
    : AppException(message, code, 503);

public sealed class RequestValidationException(IDictionary<string, string[]> errors)
    : AppException("One or more validation errors occurred.", ErrorCodes.ValidationFailed, 400)
{
    public IDictionary<string, string[]> Errors { get; } = errors;

    public RequestValidationException(string field, string error) : this(new Dictionary<string, string[]> { [field] = [error] }) { }
}
