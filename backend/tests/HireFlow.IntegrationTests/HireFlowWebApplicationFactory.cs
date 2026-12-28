using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace HireFlow.IntegrationTests;

/// <summary>
/// Boots the real API with test configuration. Integration tests use a real SQL Server database
/// (see <see cref="SqlServerFixture"/>); EF InMemory is never used for constraints or transactions.
/// </summary>
public sealed class HireFlowWebApplicationFactory : WebApplicationFactory<Program>
{
    private readonly string _connectionString;
    private readonly string _storageRoot;
    private readonly IReadOnlyDictionary<string, string?>? _overrides;

    public HireFlowWebApplicationFactory(
        string connectionString,
        string? storageRoot = null,
        IReadOnlyDictionary<string, string?>? overrides = null)
    {
        _connectionString = connectionString;
        _storageRoot = storageRoot ?? Path.Combine(Path.GetTempPath(), "hireflow-tests", Guid.NewGuid().ToString("N"));
        _overrides = overrides;
    }

    public string StorageRoot => _storageRoot;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            var settings = new Dictionary<string, string?>
            {
                ["ConnectionStrings:HireFlow"] = _connectionString,
                ["Auth:Issuer"] = "HireFlow.Tests",
                ["Auth:Audience"] = "HireFlow.Tests",
                ["Auth:SigningKey"] = "integration-test-signing-key-not-a-secret-0123456789",
                ["Auth:AccessMinutes"] = "10",
                ["Auth:RefreshDays"] = "7",
                ["Auth:RateLimit:PermitLimit"] = "1000",
                ["Auth:RateLimit:WindowSeconds"] = "60",
                ["Auth:RateLimit:PasswordResetPermitLimit"] = "1000",
                ["Auth:RateLimit:PasswordResetWindowSeconds"] = "60",
                ["Storage:Provider"] = "LocalPrivate",
                ["Storage:Root"] = _storageRoot,
                ["Email:Host"] = "localhost",
                ["Email:Port"] = "1025",
                ["Email:Username"] = "integration-tests",
                ["Email:Password"] = "integration-tests-not-a-secret",
                ["Notifications:MaxAttempts"] = "5",
                ["PublicBaseUrl"] = "http://localhost:4200",
                ["Seed:Enabled"] = "false",
            };

            if (_overrides is not null)
            {
                foreach (var pair in _overrides)
                {
                    settings[pair.Key] = pair.Value;
                }
            }

            configuration.AddInMemoryCollection(settings);
        });
    }
}
