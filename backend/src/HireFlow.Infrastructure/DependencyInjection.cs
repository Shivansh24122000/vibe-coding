using HireFlow.Application.Admin;
using HireFlow.Application.Applications;
using HireFlow.Application.Auth;
using HireFlow.Application.Candidates;
using HireFlow.Infrastructure.Candidates;
using HireFlow.Application.Common.Interfaces;
using HireFlow.Infrastructure.Storage;
using HireFlow.Application.Jobs;
using HireFlow.Application.Requisitions;
using HireFlow.Infrastructure.Admin;
using HireFlow.Infrastructure.Applications;
using HireFlow.Infrastructure.Identity;
using HireFlow.Infrastructure.Jobs;
using HireFlow.Infrastructure.Persistence;
using HireFlow.Infrastructure.Requisitions;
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

        services.AddOptions<RefreshTokenOptions>()
            .Bind(configuration.GetSection(RefreshTokenOptions.SectionName));

        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IOutboxWriter, OutboxWriter>();
        services.AddScoped<IAuditLogWriter, AuditLogWriter>();
        services.AddScoped<IAuthSessionService, RefreshTokenService>();
        services.AddScoped<IUserDirectory, UserDirectory>();
        services.AddScoped<IMasterDataService, MasterDataService>();
        services.AddScoped<IRoleAdministration, RoleAdministration>();
        services.AddScoped<IRequisitionService, RequisitionService>();
        services.AddScoped<IJobService, JobService>();
        services.AddScoped<IPublicJobService, PublicJobService>();
        services.AddScoped<IApplicationService, ApplicationService>();
        services.AddScoped<DemoDataSeeder>();
        services.AddScoped<CandidateProfileService>();
        services.AddScoped<ICandidateProfileService>(provider => provider.GetRequiredService<CandidateProfileService>());
        services.AddScoped<ICandidateService>(provider => provider.GetRequiredService<CandidateProfileService>());
        services.AddSingleton<IFileStorage, LocalPrivateFileStorage>();
        services.AddSingleton<IFileScanner, FailClosedFileScanner>();
        services.AddScoped<UserAdministration>();
        services.AddScoped<IUserAdminService>(provider => provider.GetRequiredService<UserAdministration>());
        services.AddScoped<IStaffInvitationService>(provider => provider.GetRequiredService<UserAdministration>());

        return services;
    }
}
