using HireFlow.Application.Common.Interfaces;
using HireFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace HireFlow.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<DatabaseConnectionOptions>()
            .Bind(configuration.GetSection(DatabaseConnectionOptions.SectionName))
            .Validate(
                options => !string.IsNullOrWhiteSpace(options.HireFlow),
                "ConnectionStrings:HireFlow is required. Configure it with user-secrets, environment variables or a deployment vault.")
            .ValidateOnStart();

        services.AddDbContext<HireFlowDbContext>((serviceProvider, options) =>
        {
            var databaseOptions = serviceProvider.GetRequiredService<IOptions<DatabaseConnectionOptions>>().Value;
            options.UseSqlServer(
                databaseOptions.HireFlow,
                sql => sql.MigrationsAssembly(typeof(HireFlowDbContext).Assembly.FullName));
        });

        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IOutboxWriter, OutboxWriter>();
        services.AddScoped<IAuditLogWriter, AuditLogWriter>();

        return services;
    }
}
