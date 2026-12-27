using HireFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HireFlow.IntegrationTests;

/// <summary>
/// Shared fixture that creates an isolated real SQL Server database, boots the API against it,
/// applies the EF Core migrations and drops the database on dispose.
/// </summary>
public sealed class SqlServerFixture : IAsyncLifetime
{
    private readonly string _databaseName = $"HireFlow_IT_{Guid.NewGuid():N}";
    private string _storageRoot = string.Empty;

    public string ConnectionString { get; private set; } = string.Empty;

    public HireFlowWebApplicationFactory Factory { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await using (var master = new SqlConnection(SqlServerTestConnection.Build("master")))
        {
            await master.OpenAsync();
            await using var create = master.CreateCommand();
            create.CommandText = $"CREATE DATABASE [{_databaseName}]";
            await create.ExecuteNonQueryAsync();
        }

        ConnectionString = SqlServerTestConnection.Build(_databaseName);
        _storageRoot = Path.Combine(Path.GetTempPath(), "hireflow-tests", _databaseName);
        Directory.CreateDirectory(_storageRoot);
        Factory = new HireFlowWebApplicationFactory(ConnectionString, _storageRoot);

        _ = Factory.CreateClient();
        using var scope = Factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
        await dbContext.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        if (Factory is not null)
        {
            await Factory.DisposeAsync();
        }

        SqlConnection.ClearAllPools();

        try
        {
            await using var master = new SqlConnection(SqlServerTestConnection.Build("master", connectTimeoutSeconds: 5));
            await master.OpenAsync();
            await using var drop = master.CreateCommand();
            drop.CommandText =
                $"IF DB_ID(N'{_databaseName}') IS NOT NULL BEGIN ALTER DATABASE [{_databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_databaseName}]; END";
            await drop.ExecuteNonQueryAsync();
        }
        catch (SqlException)
        {
            // Best-effort cleanup; a leftover throwaway test database must not mask test results.
        }

        if (Directory.Exists(_storageRoot))
        {
            Directory.Delete(_storageRoot, recursive: true);
        }
    }

    public IServiceScope CreateScope() => Factory.Services.CreateScope();
}

[CollectionDefinition(Name)]
public sealed class SqlServerCollection : ICollectionFixture<SqlServerFixture>
{
    public const string Name = "sql-server";
}
