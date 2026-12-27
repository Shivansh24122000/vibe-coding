using HireFlow.Application.Common.Exceptions;
using Microsoft.AspNetCore.Http;

namespace HireFlow.API.Middleware;

/// <summary>
/// Central exception boundary. Expected application exceptions become Problem Details with their
/// stable code; unexpected exceptions are logged with the trace id and only reveal that trace id.
/// Request bodies, headers, tokens and other payloads are never logged here.
/// </summary>
public sealed class ExceptionHandlingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ExceptionHandlingMiddleware> _logger;

    public ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var traceId = RequestTraceMiddleware.ResolveTraceId(context);

        try
        {
            await _next(context);
        }
        catch (AppException exception)
        {
            if (context.Response.HasStarted)
            {
                throw;
            }

            _logger.LogWarning(
                "Handled application exception {Code} with status {Status} for trace {TraceId}.",
                exception.Code,
                exception.StatusCode,
                traceId);

            var problem = ApiProblemDetails.Create(
                context,
                exception.StatusCode,
                exception.Code,
                exception.Title,
                exception.Detail,
                exception.Errors);

            context.Response.Clear();
            context.Response.StatusCode = exception.StatusCode;
            await ApiProblemDetails.WriteAsync(context, problem);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            _logger.LogDebug("Request with trace {TraceId} was aborted by the client.", traceId);
        }
        catch (Exception exception)
        {
            if (context.Response.HasStarted)
            {
                throw;
            }

            _logger.LogError(
                exception,
                "Unhandled exception of type {ExceptionType} for trace {TraceId}.",
                exception.GetType().FullName,
                traceId);

            const int status = StatusCodes.Status500InternalServerError;
            var problem = ApiProblemDetails.Create(
                context,
                status,
                "INTERNAL_ERROR",
                "An unexpected error occurred.",
                detail: null);

            context.Response.Clear();
            context.Response.StatusCode = status;
            await ApiProblemDetails.WriteAsync(context, problem);
        }
    }
}
