using HireFlow.API.Configuration;
using HireFlow.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace HireFlow.IntegrationTests;

/// <summary>
/// Verifies the Deployment §2 configuration contract: every invalid or missing required value makes
/// host startup fail fast with <see cref="OptionsValidationException"/> (ValidateOnStart).
/// </summary>
public sealed class OptionsValidationTests
{
    private const string DummyConnection =
        "Server=localhost;Database=HireFlow_OptionsTest;Trusted_Connection=True;TrustServerCertificate=True";

    [Theory]
    [InlineData("Auth:SigningKey", "", "SigningKey")]
    [InlineData("Auth:AccessMinutes", "0", "AccessMinutes")]
    [InlineData("Auth:RefreshDays", "0", "RefreshDays")]
    [InlineData("Email:Host", "", "Host")]
    [InlineData("Email:Password", "", "Password")]
    [InlineData("Email:Port", "0", "Port")]
    [InlineData("Storage:Provider", "PublicBucket", "Provider")]
    [InlineData("Notifications:MaxAttempts", "0", "MaxAttempts")]
    [InlineData("PublicBaseUrl", "not-a-url", "PublicBaseUrl")]
    public async Task Invalid_configuration_fails_startup_with_options_validation_exception(
        string key,
        string value,
        string expectedMember)
    {
        var exception = await Assert.ThrowsAsync<OptionsValidationException>(() =>
            StartHostAsync(new Dictionary<string, string?> { [key] = value }));

        Assert.Contains(expectedMember, exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Azure_blob_storage_requires_connection_string()
    {
        var exception = await Assert.ThrowsAsync<OptionsValidationException>(() =>
            StartHostAsync(new Dictionary<string, string?> { ["Storage:Provider"] = "AzureBlob" }));

        Assert.Contains("Storage:ConnectionString", exception.Message);
    }

    [Fact]
    public async Task Missing_connection_string_fails_startup_with_options_validation_exception()
    {
        var exception = await Assert.ThrowsAsync<OptionsValidationException>(() =>
            StartHostAsync(new Dictionary<string, string?> { ["ConnectionStrings:HireFlow"] = string.Empty }));

        Assert.Contains("ConnectionStrings:HireFlow", exception.Message);
    }

    [Fact]
    public async Task Valid_configuration_allows_host_to_start()
    {
        await StartHostAsync(new Dictionary<string, string?>());
    }

    private static async Task StartHostAsync(IReadOnlyDictionary<string, string?> overrides)
    {
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:HireFlow"] = DummyConnection,
            ["Auth:Issuer"] = "HireFlow.Tests",
            ["Auth:Audience"] = "HireFlow.Tests",
            ["Auth:SigningKey"] = "integration-test-signing-key-not-a-secret-0123456789",
            ["Auth:AccessMinutes"] = "10",
            ["Auth:RefreshDays"] = "7",
            ["Storage:Provider"] = "LocalPrivate",
            ["Storage:Root"] = Path.Combine(Path.GetTempPath(), "hireflow-tests", "storage"),
            ["Email:Host"] = "localhost",
            ["Email:Port"] = "1025",
            ["Email:Username"] = "integration-tests",
            ["Email:Password"] = "integration-tests-not-a-secret",
            ["Notifications:MaxAttempts"] = "5",
            ["PublicBaseUrl"] = "http://localhost:4200",
            ["Seed:Enabled"] = "false",
        };

        foreach (var pair in overrides)
        {
            settings[pair.Key] = pair.Value;
        }

        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(settings);
        builder.Services.AddValidatedOptions(builder.Configuration);
        builder.Services.AddInfrastructure(builder.Configuration);

        using var host = builder.Build();
        await host.StartAsync();
        await host.StopAsync();
    }
}
