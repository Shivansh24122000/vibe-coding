using Microsoft.Data.SqlClient;

namespace HireFlow.IntegrationTests;

/// <summary>
/// Builds connections to a real local/CI SQL Server. Locally the default server is the machine's
/// SQL Express instance (`DESKTOP-NBCGOQ1\SQLEXPRESS`) with Windows integrated authentication;
/// CI supplies HIREFLOW_TEST_SQL_SERVER, HIREFLOW_TEST_SQL_USER and HIREFLOW_TEST_SQL_PASSWORD.
/// No credentials or full connection strings are committed.
/// </summary>
internal static class SqlServerTestConnection
{
    public const string DefaultLocalServer = @"DESKTOP-NBCGOQ1\SQLEXPRESS";

    public static string Server => Get("HIREFLOW_TEST_SQL_SERVER") ?? DefaultLocalServer;

    public static string? User => Get("HIREFLOW_TEST_SQL_USER");

    public static string? Password => Get("HIREFLOW_TEST_SQL_PASSWORD");

    public static string Build(string database, int connectTimeoutSeconds = 15)
    {
        var builder = new SqlConnectionStringBuilder
        {
            DataSource = Server,
            InitialCatalog = database,
            TrustServerCertificate = true,
            Encrypt = true,
            ConnectTimeout = connectTimeoutSeconds,
            Pooling = false,
        };

        if (!string.IsNullOrWhiteSpace(User))
        {
            builder.IntegratedSecurity = false;
            builder.UserID = User;
            builder.Password = Password ?? string.Empty;
        }
        else
        {
            builder.IntegratedSecurity = true;
        }

        return builder.ConnectionString;
    }

    private static string? Get(string name)
    {
        var value = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }
}
