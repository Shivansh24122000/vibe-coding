using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HireFlow.Application.Authorization;
using HireFlow.Domain.Candidates;
using HireFlow.Domain.Organization;
using HireFlow.Infrastructure.Identity;
using HireFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HireFlow.IntegrationTests;

[Collection(SqlServerCollection.Name)]
public sealed class DemoSeedTests(SqlServerFixture sql)
{
    [Fact]
    public async Task Seeds_only_when_enabled_in_development_and_preserves_data_on_rerun()
    {
        var enabled = new Dictionary<string, string?> { ["Seed:Enabled"] = "true" };
        var directory = Path.Combine(sql.Factory.StorageRoot, "demo-seed");

        using (var configured = new HireFlowWebApplicationFactory(sql.ConnectionString, sql.Factory.StorageRoot, enabled))
        using (var production = configured.WithWebHostBuilder(web => web.UseEnvironment("Production")))
        using (var client = production.CreateClient())
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);
        }

        using (var developmentDisabled = sql.Factory.WithWebHostBuilder(web => web.UseEnvironment("Development")))
        using (var client = developmentDisabled.CreateClient())
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);
        }

        Assert.False(Directory.Exists(directory));
        using (var scope = sql.CreateScope())
        {
            Assert.False(await scope.ServiceProvider.GetRequiredService<HireFlowDbContext>()
                .Users.AnyAsync(user => user.NormalizedEmail == "ADMIN@HIREFLOW.EXAMPLE"));
        }

        using var seedFactory = new HireFlowWebApplicationFactory(sql.ConnectionString, sql.Factory.StorageRoot, enabled);
        using var first = seedFactory.WithWebHostBuilder(web => web.UseEnvironment("Development"));
        using var firstClient = first.CreateClient();
        var credentialPath = Assert.Single(Directory.GetFiles(directory, "credentials-*.json"));
        var initialFile = await File.ReadAllTextAsync(credentialPath);
        using var document = JsonDocument.Parse(initialFile);
        var accounts = document.RootElement.EnumerateArray().ToArray();
        Assert.Equal(6, accounts.Length);
        Assert.Equal(AppRoles.All.Order(), accounts.Select(account => account.GetProperty("role").GetString()!).Order());
        Assert.Equal(6, accounts.Select(account => account.GetProperty("password").GetString()).Distinct().Count());

        using (var scope = sql.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<HireFlowUser>>();
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            foreach (var account in accounts)
            {
                var user = Assert.IsType<HireFlowUser>(await users.FindByEmailAsync(account.GetProperty("email").GetString()!));
                Assert.True(user.EmailConfirmed);
                Assert.True(await users.CheckPasswordAsync(user, account.GetProperty("password").GetString()!));
                Assert.Equal([account.GetProperty("role").GetString()!], await users.GetRolesAsync(user));
            }

            Assert.Equal(5, await database.Set<EmployeeProfile>().CountAsync(profile => profile.EmployeeCode.StartsWith("DEMO-")));
            var candidate = await users.FindByEmailAsync("candidate@hireflow.example");
            Assert.True(await database.Set<CandidateProfile>().AnyAsync(profile => profile.UserId == candidate!.Id));
            Assert.True(await database.Set<Designation>().AnyAsync(row => row.Name == "Demo HR Specialist"));
            Assert.True(await database.Set<Location>().AnyAsync(row => row.Name == "Bengaluru"));
            Assert.True(await database.Set<Skill>().AnyAsync(row => row.NormalizedName == "SQL SERVER"));
            Assert.True(await database.Set<EmploymentType>().AnyAsync(row => row.Code == "FULL-TIME"));
            Assert.True(await database.Set<WorkMode>().AnyAsync(row => row.Code == "HYBRID"));
            Assert.True(await database.Set<InterviewType>().AnyAsync(row => row.Code == "TECHNICAL"));
            Assert.True(await database.Set<RejectionReason>().AnyAsync(row => row.Code == "SKILL-MATCH"));
            var department = await database.Set<Department>().SingleAsync(row => row.Code == "DEMO-PEOPLE");
            department.Name = "Locally edited department";
            department.IsActive = false;
            var recruiter = await users.FindByEmailAsync("recruiter@hireflow.example");
            recruiter!.IsActive = false;
            Assert.True((await users.UpdateAsync(recruiter)).Succeeded);
            await database.SaveChangesAsync();
        }

        using var second = seedFactory.WithWebHostBuilder(web => web.UseEnvironment("Development"));
        using var secondClient = second.CreateClient();
        Assert.Equal(initialFile, await File.ReadAllTextAsync(credentialPath));
        Assert.Single(Directory.GetFiles(directory));

        using var verification = sql.CreateScope();
        var stored = verification.ServiceProvider.GetRequiredService<HireFlowDbContext>();
        Assert.Equal(6, await stored.Users.CountAsync(user => user.NormalizedEmail!.EndsWith("@HIREFLOW.EXAMPLE")));
        Assert.False(await stored.Users.Where(user => user.NormalizedEmail == "RECRUITER@HIREFLOW.EXAMPLE")
            .Select(user => user.IsActive).SingleAsync());
        var preserved = await stored.Set<Department>().SingleAsync(row => row.Code == "DEMO-PEOPLE");
        Assert.Equal("Locally edited department", preserved.Name);
        Assert.False(preserved.IsActive);

        var login = accounts.Single(account => account.GetProperty("role").GetString() == AppRoles.Admin);
        using var response = await secondClient.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = login.GetProperty("email").GetString(), password = login.GetProperty("password").GetString(),
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
