using System.Net;
using System.Text.Json;
using HireFlow.API.Middleware;
using HireFlow.Application.Common.Exceptions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace HireFlow.IntegrationTests;

[Collection(SqlServerCollection.Name)]
public sealed class ProblemDetailsTests(SqlServerFixture fixture)
{
    [Fact]
    public async Task Unknown_route_returns_problem_details_with_code_and_trace_id()
    {
        var client = fixture.Factory.CreateClient();

        var response = await client.GetAsync("/api/v1/does-not-exist");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(ApiProblemDetails.ContentType, response.Content.Headers.ContentType?.MediaType);

        var body = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        Assert.Equal(404, root.GetProperty("status").GetInt32());
        Assert.Equal("NOT_FOUND", root.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("title").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("type").GetString()));

        var traceId = root.GetProperty("traceId").GetString();
        Assert.False(string.IsNullOrWhiteSpace(traceId));
        Assert.Equal(traceId, response.Headers.GetValues("X-Trace-Id").Single());
    }

    [Theory]
    [InlineData(400, "VALIDATION_FAILED")]
    [InlineData(401, "UNAUTHENTICATED")]
    [InlineData(403, "FORBIDDEN")]
    [InlineData(404, "NOT_FOUND")]
    [InlineData(409, "APPLICATION_DUPLICATE")]
    [InlineData(412, "PRECONDITION_FAILED")]
    [InlineData(413, "PAYLOAD_TOO_LARGE")]
    [InlineData(415, "UNSUPPORTED_MEDIA_TYPE")]
    [InlineData(428, "PRECONDITION_REQUIRED")]
    [InlineData(429, "TOO_MANY_REQUESTS")]
    public async Task Application_exceptions_map_to_problem_details(int status, string code)
    {
        var result = await InvokeMiddlewareAsync(CreateException(status));

        Assert.Equal(status, result.StatusCode);
        Assert.Equal(ApiProblemDetails.ContentType, result.ContentType);

        using var document = JsonDocument.Parse(result.Body);
        var root = document.RootElement;
        Assert.Equal(status, root.GetProperty("status").GetInt32());
        Assert.Equal(code, root.GetProperty("code").GetString());
        Assert.Equal("trace-test-123", root.GetProperty("traceId").GetString());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("title").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("type").GetString()));

        if (status == 400)
        {
            Assert.Equal(
                "The Title field is required.",
                root.GetProperty("errors").GetProperty("Title")[0].GetString());
        }
    }

    [Fact]
    public async Task Unexpected_exceptions_return_generic_500_without_leaking_details()
    {
        var result = await InvokeMiddlewareAsync(
            new InvalidOperationException("SENSITIVE-DATABASE-DETAILS salary=999999 candidate@example.test"));

        Assert.Equal(500, result.StatusCode);
        Assert.Equal(ApiProblemDetails.ContentType, result.ContentType);
        Assert.DoesNotContain("SENSITIVE-DATABASE-DETAILS", result.Body);
        Assert.DoesNotContain("salary", result.Body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("candidate@example.test", result.Body);

        using var document = JsonDocument.Parse(result.Body);
        var root = document.RootElement;
        Assert.Equal(500, root.GetProperty("status").GetInt32());
        Assert.Equal("INTERNAL_ERROR", root.GetProperty("code").GetString());
        Assert.Equal("trace-test-123", root.GetProperty("traceId").GetString());
        Assert.False(root.TryGetProperty("detail", out var detail) && detail.ValueKind == JsonValueKind.String);
    }

    private static async Task<(int StatusCode, string? ContentType, string Body)> InvokeMiddlewareAsync(Exception exception)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddProblemDetails();
        await using var provider = services.BuildServiceProvider();

        var context = new DefaultHttpContext { RequestServices = provider };
        context.Request.Path = "/api/v1/test";
        context.TraceIdentifier = "trace-test-123";
        context.Response.Body = new MemoryStream();

        var middleware = new ExceptionHandlingMiddleware(
            _ => throw exception,
            NullLogger<ExceptionHandlingMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        context.Response.Body.Position = 0;
        using var reader = new StreamReader(context.Response.Body);
        var body = await reader.ReadToEndAsync();
        return (context.Response.StatusCode, context.Response.ContentType, body);
    }

    private static Exception CreateException(int status) => status switch
    {
        400 => new ValidationAppException(errors: new Dictionary<string, string[]>
        {
            ["Title"] = ["The Title field is required."],
        }),
        401 => new UnauthorizedAppException(),
        403 => new ForbiddenAppException(),
        404 => new NotFoundAppException(),
        409 => new ConflictAppException("An application already exists for this job.", "APPLICATION_DUPLICATE"),
        412 => new PreconditionFailedAppException(),
        413 => new PayloadTooLargeAppException(),
        415 => new UnsupportedMediaTypeAppException(),
        428 => new PreconditionRequiredAppException(),
        429 => new TooManyRequestsAppException(),
        _ => throw new ArgumentOutOfRangeException(nameof(status)),
    };
}
