namespace HireFlow.Application.Common.Exceptions;

/// <summary>
/// Base class for expected application errors that map to a Problem Details response.
/// </summary>
public abstract class AppException : Exception
{
    protected AppException(
        int statusCode,
        string code,
        string title,
        string detail,
        IReadOnlyDictionary<string, string[]>? errors = null,
        Exception? innerException = null)
        : base(detail, innerException)
    {
        StatusCode = statusCode;
        Code = code;
        Title = title;
        Detail = detail;
        Errors = errors;
    }

    public int StatusCode { get; }

    public string Code { get; }

    public string Title { get; }

    public string Detail { get; }

    public IReadOnlyDictionary<string, string[]>? Errors { get; }
}

public sealed class ValidationAppException : AppException
{
    public const string DefaultCode = "VALIDATION_FAILED";

    public ValidationAppException(
        string detail = "One or more validation errors occurred.",
        IReadOnlyDictionary<string, string[]>? errors = null,
        string code = DefaultCode)
        : base(400, code, "Validation failed", detail, errors)
    {
    }
}

public sealed class UnauthorizedAppException : AppException
{
    public const string DefaultCode = "UNAUTHENTICATED";

    public UnauthorizedAppException(string detail = "Authentication is required.", string code = DefaultCode)
        : base(401, code, "Unauthorized", detail)
    {
    }
}

public sealed class ForbiddenAppException : AppException
{
    public const string DefaultCode = "FORBIDDEN";

    public ForbiddenAppException(string detail = "You do not have access to this resource.", string code = DefaultCode)
        : base(403, code, "Forbidden", detail)
    {
    }
}

public sealed class NotFoundAppException : AppException
{
    public const string DefaultCode = "NOT_FOUND";

    public NotFoundAppException(string detail = "The requested resource was not found.", string code = DefaultCode)
        : base(404, code, "Not found", detail)
    {
    }
}

public sealed class ConflictAppException : AppException
{
    public const string DefaultCode = "CONFLICT";

    public ConflictAppException(string detail, string code = DefaultCode)
        : base(409, code, "Conflict", detail)
    {
    }
}

public sealed class PreconditionFailedAppException : AppException
{
    public const string DefaultCode = "PRECONDITION_FAILED";

    public PreconditionFailedAppException(
        string detail = "The resource was modified by another request. Reload and try again.",
        string code = DefaultCode)
        : base(412, code, "Precondition failed", detail)
    {
    }
}

public sealed class PreconditionRequiredAppException : AppException
{
    public const string DefaultCode = "PRECONDITION_REQUIRED";

    public PreconditionRequiredAppException(
        string detail = "The If-Match header is required for this request.",
        string code = DefaultCode)
        : base(428, code, "Precondition required", detail)
    {
    }
}

public sealed class PayloadTooLargeAppException : AppException
{
    public const string DefaultCode = "PAYLOAD_TOO_LARGE";

    public PayloadTooLargeAppException(string detail = "The uploaded payload is too large.", string code = DefaultCode)
        : base(413, code, "Payload too large", detail)
    {
    }
}

public sealed class UnsupportedMediaTypeAppException : AppException
{
    public const string DefaultCode = "UNSUPPORTED_MEDIA_TYPE";

    public UnsupportedMediaTypeAppException(string detail = "The media type is not supported.", string code = DefaultCode)
        : base(415, code, "Unsupported media type", detail)
    {
    }
}

public sealed class TooManyRequestsAppException : AppException
{
    public const string DefaultCode = "TOO_MANY_REQUESTS";

    public TooManyRequestsAppException(string detail = "Too many requests. Try again later.", string code = DefaultCode)
        : base(429, code, "Too many requests", detail)
    {
    }
}
