using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace HireFlow.Infrastructure.Persistence;

/// <summary>
/// Design-time factory used by `dotnet ef`. Reads ConnectionStrings__HireFlow from the environment
/// (or user-secrets via the startup project when using the API host); no connection string is stored here.
/// </summary>
public sealed class HireFlowDbContextFactory : IDesignTimeDbContextFactory<HireFlowDbContext>
{
    public HireFlowDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__HireFlow");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "ConnectionStrings__HireFlow must be set in the environment before running dotnet ef commands.");
        }

        var options = new DbContextOptionsBuilder<HireFlowDbContext>()
            .UseSqlServer(connectionString, sql => sql.MigrationsAssembly(typeof(HireFlowDbContext).Assembly.FullName))
            .Options;

        return new HireFlowDbContext(options);
    }
}
