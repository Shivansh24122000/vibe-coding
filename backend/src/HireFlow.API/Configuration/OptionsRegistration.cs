using HireFlow.Infrastructure.Storage;
using Microsoft.Extensions.Options;

namespace HireFlow.API.Configuration;

/// <summary>
/// Registers and validates every configuration key listed in Deployment §2. Required secrets
/// (signing key, SMTP credentials, connection string) come from user-secrets or environment variables;
/// startup fails fast when a key is missing or invalid.
/// </summary>
public static class OptionsRegistration
{
    public static IServiceCollection AddValidatedOptions(
        this IServiceCollection services, IConfiguration configuration, string? contentRootPath = null)
    {
        var root = string.IsNullOrWhiteSpace(contentRootPath) ? Directory.GetCurrentDirectory() : contentRootPath;
        services.AddOptions<AuthOptions>()
            .Bind(configuration.GetSection(AuthOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<StorageOptions>()
            .Bind(configuration.GetSection(StorageOptions.SectionName))
            .PostConfigure(options =>
            {
                if (!string.IsNullOrWhiteSpace(options.Root))
                {
                    options.Root = Path.GetFullPath(options.Root, root);
                }
            })
            .ValidateDataAnnotations()
            .Validate(
                options => options.Provider != StorageOptions.AzureBlob || !string.IsNullOrWhiteSpace(options.ConnectionString),
                "Storage:ConnectionString is required when Storage:Provider is AzureBlob.")
            .ValidateOnStart();

        services.AddOptions<EmailOptions>()
            .Bind(configuration.GetSection(EmailOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<NotificationsOptions>()
            .Bind(configuration.GetSection(NotificationsOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<SeedOptions>()
            .Bind(configuration.GetSection(SeedOptions.SectionName))
            .ValidateOnStart();

        services.AddOptions<AuthRateLimitOptions>()
            .Bind(configuration.GetSection(AuthRateLimitOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<PublicBaseUrlOptions>()
            .Configure(options => options.PublicBaseUrl = configuration["PublicBaseUrl"] ?? string.Empty)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        return services;
    }
}
