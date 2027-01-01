using System.Text;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using HireFlow.API.Auth;
using HireFlow.API.Authorization;
using HireFlow.Application.Auth;
using HireFlow.Application.Authorization;
using Microsoft.AspNetCore.Authorization;
using HireFlow.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using HireFlow.API.Configuration;
using HireFlow.API.Middleware;
using HireFlow.Application.Common.Interfaces;
using HireFlow.Infrastructure;
using HireFlow.Infrastructure.Persistence;
using HireFlow.Infrastructure.Storage;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((context, services, loggerConfiguration) => loggerConfiguration
    .ReadFrom.Configuration(context.Configuration)
    .Enrich.FromLogContext()
    .Enrich.WithProperty("Application", "HireFlow.API"));

builder.Services.AddValidatedOptions(builder.Configuration, builder.Environment.ContentRootPath);
builder.Services.AddInfrastructure(builder.Configuration);
if (!builder.Environment.IsProduction())
{
    // A deterministic scanner double is allowed only outside Production. Production keeps the
    // fail-closed scanner registered by AddInfrastructure until a real scanner provider is configured.
    builder.Services.Replace(ServiceDescriptor.Singleton<IFileScanner, DevelopmentFileScanner>());
}

builder.Services.AddOptions<StorageOptions>()
    .Validate(options =>
        {
            if (!string.Equals(options.Provider, StorageOptions.LocalPrivate, StringComparison.Ordinal)
                || string.IsNullOrWhiteSpace(options.Root))
            {
                return true;
            }

            var webRoot = builder.Environment.WebRootPath is { Length: > 0 } configuredWebRoot
                ? configuredWebRoot
                : Path.Combine(builder.Environment.ContentRootPath, "wwwroot");
            var root = Path.GetFullPath(options.Root);
            var relative = Path.GetRelativePath(Path.GetFullPath(webRoot), root);
            return relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                || Path.IsPathRooted(relative);
        },
        "Storage:Root must be outside the web root for LocalPrivate storage.")
    .ValidateOnStart();
builder.Services.AddDataProtection();
builder.Services.AddIdentityCore<HireFlowUser>(options =>
{
    options.User.RequireUniqueEmail = true;
    options.User.AllowedUserNameCharacters = string.Empty;
    options.SignIn.RequireConfirmedEmail = true;
    options.Lockout.AllowedForNewUsers = true;
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    options.Password.RequiredLength = 15;
    options.Password.RequireDigit = false;
    options.Password.RequireLowercase = false;
    options.Password.RequireUppercase = false;
    options.Password.RequireNonAlphanumeric = false;
})
    .AddRoles<IdentityRole<Guid>>()
    .AddEntityFrameworkStores<HireFlowDbContext>()
    .AddDefaultTokenProviders();
builder.Services.Configure<DataProtectionTokenProviderOptions>(options =>
    options.TokenLifespan = TimeSpan.FromHours(24));
builder.Services.AddScoped<IAccountService, AccountService>();
builder.Services.AddScoped<IEmailSender, VerificationEmailSender>();
builder.Services.AddSingleton<JwtTokenIssuer>();
builder.Services.AddSingleton<AuthCookieService>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<AuthOptions>>((options, authOptionsAccessor) =>
    {
        var auth = authOptionsAccessor.Value;
        options.MapInboundClaims = false;
        options.IncludeErrorDetails = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = auth.Issuer,
            ValidateAudience = true,
            ValidAudience = auth.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(auth.SigningKey)),
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ClockSkew = TimeSpan.Zero,
            NameClaimType = AuthClaims.Name,
            RoleClaimType = AuthClaims.Role,
        };
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var subject = context.Principal?.FindFirst(AuthClaims.UserId)?.Value;
                var securityStamp = context.Principal?.FindFirst(AuthClaims.SecurityStamp)?.Value;
                var session = context.Principal?.FindFirst(AuthClaims.SessionId)?.Value;
                if (!Guid.TryParse(subject, out var userId)
                    || string.IsNullOrWhiteSpace(securityStamp)
                    || !Guid.TryParse(session, out var familyId))
                {
                    context.Fail("Invalid access token claims.");
                    return;
                }

                var database = context.HttpContext.RequestServices.GetRequiredService<HireFlowDbContext>();
                var account = await database.Users
                    .AsNoTracking()
                    .Where(user => user.Id == userId)
                    .Select(user => new { user.IsActive, user.EmailConfirmed, user.SecurityStamp })
                    .SingleOrDefaultAsync(context.HttpContext.RequestAborted);

                var now = context.HttpContext.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
                var sessionActive = account is { IsActive: true, EmailConfirmed: true }
                    && string.Equals(account.SecurityStamp, securityStamp, StringComparison.Ordinal)
                    && await database.RefreshTokens
                        .AsNoTracking()
                        .AnyAsync(
                            token => token.UserId == userId
                                && token.FamilyId == familyId
                                && token.RevokedAtUtc == null
                                && token.ExpiresAtUtc > now,
                            context.HttpContext.RequestAborted);

                if (!sessionActive)
                {
                    context.Fail("The account is disabled or the session is no longer valid.");
                }
            },
        };
    });

builder.Services.AddAuthorization(options =>
{
    // Default deny: endpoints are protected unless they explicitly opt into [AllowAnonymous].
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();
});
builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
builder.Services.AddSingleton<IAuthorizationHandler, ScopedResourceAuthorizationHandler>();

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(AuthRateLimitPolicies.Auth, context =>
    {
        var limits = context.RequestServices.GetRequiredService<IOptions<AuthRateLimitOptions>>().Value;
        return RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = limits.PermitLimit,
                Window = TimeSpan.FromSeconds(limits.WindowSeconds),
            });
    });
    options.AddPolicy(AuthRateLimitPolicies.PasswordReset, context =>
    {
        var limits = context.RequestServices.GetRequiredService<IOptions<AuthRateLimitOptions>>().Value;
        return RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = limits.PasswordResetPermitLimit,
                Window = TimeSpan.FromSeconds(limits.PasswordResetWindowSeconds),
            });
    });
});

builder.Services.AddControllers().AddJsonOptions(options =>
{
    options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

builder.Services.Configure<ApiBehaviorOptions>(options =>
{
    options.InvalidModelStateResponseFactory = context =>
    {
        var errors = context.ModelState
            .Where(pair => pair.Value is not null && pair.Value.Errors.Count > 0)
            .ToDictionary(
                pair => pair.Key,
                pair => pair.Value!.Errors
                    .Select(error => string.IsNullOrWhiteSpace(error.ErrorMessage) ? "Invalid value." : error.ErrorMessage)
                    .ToArray());

        var problem = ApiProblemDetails.Create(
            context.HttpContext,
            StatusCodes.Status400BadRequest,
            "VALIDATION_FAILED",
            "Validation failed",
            "One or more validation errors occurred.",
            errors);

        return new ObjectResult(problem)
        {
            StatusCode = StatusCodes.Status400BadRequest,
            ContentTypes = { ApiProblemDetails.ContentType },
        };
    };
});

builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks()
    .AddDbContextCheck<HireFlowDbContext>("database", tags: ["ready"]);

var app = builder.Build();

app.UseMiddleware<RequestTraceMiddleware>();
app.UseMiddleware<ExceptionHandlingMiddleware>();
app.UseSerilogRequestLogging(options =>
{
    options.MessageTemplate = "HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed:0.0000} ms (trace {TraceId})";
    options.EnrichDiagnosticContext = (diagnosticContext, httpContext) =>
        diagnosticContext.Set("TraceId", RequestTraceMiddleware.ResolveTraceId(httpContext));
});
app.UseStatusCodePages(async statusCodeContext =>
{
    var httpContext = statusCodeContext.HttpContext;
    var problem = ApiProblemDetails.CreateForStatus(httpContext, httpContext.Response.StatusCode);
    await ApiProblemDetails.WriteAsync(httpContext, problem);
});

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
}

if (!app.Environment.IsDevelopment() && !app.Environment.IsEnvironment("Testing"))
{
    app.UseHttpsRedirection();
}

app.UseRouting();
app.UseRateLimiter();
app.Use(async (context, next) =>
{
    if (context.GetEndpoint() is null)
    {
        // Default-deny fallback authorization applies to mapped endpoints; unmatched routes stay
        // 404 so status code pages can return their Problem Details response.
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }

    await next();
});
app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = _ => false,
    ResponseWriter = WriteHealthResponseAsync,
}).AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = registration => registration.Tags.Contains("ready"),
    ResponseWriter = WriteHealthResponseAsync,
}).AllowAnonymous();

app.MapControllers();

await app.SeedDemoDataAsync();
app.Run();

static Task WriteHealthResponseAsync(HttpContext context, HealthReport report)
{
    context.Response.ContentType = "application/json; charset=utf-8";
    var payload = new
    {
        status = report.Status.ToString(),
        checks = report.Entries.ToDictionary(entry => entry.Key, entry => entry.Value.Status.ToString()),
    };
    return context.Response.WriteAsJsonAsync(payload);
}

public partial class Program;
