using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Serilog.Context;

namespace HireFlow.API.Middleware;

/// <summary>
/// Pushes the request trace id into the structured log context and echoes it on every response
/// as <c>X-Trace-Id</c>, matching the <c>traceId</c> returned in Problem Details.
/// </summary>
public sealed class RequestTraceMiddleware
{
    public const string HeaderName = "X-Trace-Id";

    private readonly RequestDelegate _next;

    public RequestTraceMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    /// <summary>The single trace id used by logs, responses and Problem Details for this request.</summary>
    public static string ResolveTraceId(HttpContext context) => Activity.Current?.Id ?? context.TraceIdentifier;

    public async Task InvokeAsync(HttpContext context)
    {
        var traceId = ResolveTraceId(context);
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = traceId;
            return Task.CompletedTask;
        });

        using (LogContext.PushProperty("TraceId", traceId))
        {
            await _next(context);
        }
    }
}
