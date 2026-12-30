using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace HireFlow.API.Middleware;

/// <summary>
/// Creates RFC 7807-style Problem Details with the HireFlow extensions: stable <c>code</c> and <c>traceId</c>
/// (plus <c>errors</c> for validation failures).
/// </summary>
public static class ApiProblemDetails
{
    public const string ContentType = "application/problem+json";

    public static ProblemDetails Create(
        HttpContext context,
        int status,
        string code,
        string title,
        string? detail = null,
        IReadOnlyDictionary<string, string[]>? errors = null)
    {
        var problem = new ProblemDetails
        {
            Status = status,
            Title = title,
            Type = $"https://httpstatuses.io/{status}",
            Detail = detail,
            Instance = context.Request.Path.HasValue ? context.Request.Path.Value : "/",
        };
        problem.Extensions["code"] = code;
        problem.Extensions["traceId"] = RequestTraceMiddleware.ResolveTraceId(context);
        if (errors is not null)
        {
            // Kept as an explicit extension so both Problem Details service writers and MVC's
            // ObjectResult serializer emit the field errors for validation failures.
            problem.Extensions["errors"] = errors.ToDictionary(pair => pair.Key, pair => pair.Value);
        }

        return problem;
    }

    public static ProblemDetails CreateForStatus(HttpContext context, int status)
    {
        var (code, title, detail) = ForStatus(status);
        return Create(context, status, code, title, detail);
    }

    public static (string Code, string Title, string? Detail) ForStatus(int status) => status switch
    {
        StatusCodes.Status400BadRequest => ("BAD_REQUEST", "Bad request", "The request could not be understood."),
        StatusCodes.Status401Unauthorized => ("UNAUTHENTICATED", "Unauthorized", "Authentication is required."),
        StatusCodes.Status403Forbidden => ("FORBIDDEN", "Forbidden", "You do not have access to this resource."),
        StatusCodes.Status404NotFound => ("NOT_FOUND", "Not found", "The requested resource was not found."),
        StatusCodes.Status405MethodNotAllowed => ("METHOD_NOT_ALLOWED", "Method not allowed", "The HTTP method is not allowed for this resource."),
        StatusCodes.Status409Conflict => ("CONFLICT", "Conflict", "The request conflicts with the current state of the resource."),
        StatusCodes.Status412PreconditionFailed => ("PRECONDITION_FAILED", "Precondition failed", "The resource was modified by another request."),
        StatusCodes.Status413PayloadTooLarge => ("PAYLOAD_TOO_LARGE", "Payload too large", "The uploaded payload is too large."),
        StatusCodes.Status415UnsupportedMediaType => ("UNSUPPORTED_MEDIA_TYPE", "Unsupported media type", "The media type is not supported."),
        StatusCodes.Status428PreconditionRequired => ("PRECONDITION_REQUIRED", "Precondition required", "The If-Match header is required for this request."),
        StatusCodes.Status429TooManyRequests => ("TOO_MANY_REQUESTS", "Too many requests", "Too many requests. Try again later."),
        _ => ("INTERNAL_ERROR", "An unexpected error occurred.", null),
    };

    public static async Task WriteAsync(HttpContext context, ProblemDetails problem)
    {
        var service = context.RequestServices.GetService<IProblemDetailsService>();
        if (service is not null)
        {
            await service.WriteAsync(new ProblemDetailsContext
            {
                HttpContext = context,
                ProblemDetails = problem,
            });
            return;
        }

        context.Response.StatusCode = problem.Status ?? StatusCodes.Status500InternalServerError;
        context.Response.ContentType = ContentType;
        await context.Response.WriteAsJsonAsync(problem, cancellationToken: context.RequestAborted);
    }
}
