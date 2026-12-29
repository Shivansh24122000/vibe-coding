using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using HireFlow.Application.Authorization;
using HireFlow.Domain.Organization;
using HireFlow.Infrastructure.Identity;
using HireFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HireFlow.IntegrationTests;

[Collection(SqlServerCollection.Name)]
public sealed class MasterDataTests(SqlServerFixture sql)
{
    [Fact]
    public async Task Admin_can_manage_all_allowlisted_types_and_referenced_inactive_skills_are_retained()
    {
        using var client = sql.Factory.CreateClient();
        var suffix = Guid.NewGuid().ToString("N");
        var admin = await SignInAsync(client, AppRoles.Admin);
        var recruiter = await SignInAsync(client, AppRoles.Recruiter);

        using var denied = await Send(HttpMethod.Post, "/api/v1/masters/skills", recruiter, new { name = "Denied" });
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var unsupported = await Send(HttpMethod.Get, "/api/v1/masters/aspnetusers", admin);
        Assert.Equal(HttpStatusCode.NotFound, unsupported.StatusCode);

        (string Type, bool Coded)[] types =
        [
            ("departments", true), ("designations", false), ("locations", false), ("skills", false),
            ("employment-types", true), ("work-modes", true), ("interview-types", true), ("rejection-reasons", true),
        ];

        foreach (var (type, coded) in types)
        {
            var path = $"/api/v1/masters/{type}";
            var name = $"Master {suffix}";
            var code = coded ? suffix : null;
            using var created = await Send(HttpMethod.Post, path, admin, new { name, code });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var item = await created.Content.ReadFromJsonAsync<JsonElement>();
            var id = item.GetProperty("id").GetInt64();
            var etag = created.Headers.ETag!.Tag;
            Assert.Equal(coded ? suffix.ToUpperInvariant() : null, item.GetProperty("code").GetString());

            using var second = await Send(HttpMethod.Post, path, admin,
                new { name = $"{name} second", code = coded ? $"N-{suffix}" : null });
            Assert.Equal(HttpStatusCode.Created, second.StatusCode);
            using var list = await Send(HttpMethod.Get, $"{path}?search={suffix}&pageSize=1&page=2", recruiter);
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            var page = await list.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(2, page.GetProperty("totalRecords").GetInt32());
            Assert.Equal(2, page.GetProperty("totalPages").GetInt32());
            Assert.Equal($"{name} second", page.GetProperty("items")[0].GetProperty("name").GetString());

            if (type == "skills")
            {
                using var duplicate = await Send(HttpMethod.Post, path, admin, new { name = name.ToUpperInvariant() });
                Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

                using var scope = sql.CreateScope();
                var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
                // Future requisition and job tables are separate slices. Model the same restrictive FK in this fixture.
                await database.Database.ExecuteSqlRawAsync("""
                    CREATE TABLE dbo.MasterSkillTestReference
                    (SkillId bigint NOT NULL PRIMARY KEY REFERENCES dbo.Skills(SkillId));
                    """);
                await database.Database.ExecuteSqlInterpolatedAsync(
                    $"INSERT INTO dbo.MasterSkillTestReference (SkillId) VALUES ({id});");
            }

            var newName = $"Edited {suffix}";
            using var edited = await Send(HttpMethod.Put, $"{path}/{id}", admin,
                new { name = newName, code, isActive = true }, etag);
            Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
            using var stale = await Send(HttpMethod.Put, $"{path}/{id}", admin,
                new { name = newName, code, isActive = false }, etag);
            Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
            using var deactivated = await Send(HttpMethod.Put, $"{path}/{id}", admin,
                new { name = newName, code, isActive = false }, edited.Headers.ETag!.Tag);
            Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);
            using var lookup = await Send(HttpMethod.Get, $"{path}?search=Edited%20{suffix}&includeInactive=true", recruiter);
            var inactiveLookup = await lookup.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(0, inactiveLookup.GetProperty("totalRecords").GetInt32());
            using var visible = await Send(HttpMethod.Get, $"{path}?search=Edited%20{suffix}&includeInactive=true", admin);
            var inactiveAdmin = await visible.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(1, inactiveAdmin.GetProperty("totalRecords").GetInt32());

            if (type == "skills")
            {
                using var hardDelete = await Send(HttpMethod.Delete, $"{path}/{id}", admin);
                Assert.Equal(HttpStatusCode.MethodNotAllowed, hardDelete.StatusCode);
                using var scope = sql.CreateScope();
                var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
                Assert.False((await database.Set<Skill>().SingleAsync(skill => skill.SkillId == id)).IsActive);
                var references = await database.Database.SqlQueryRaw<long>("SELECT SkillId AS Value FROM dbo.MasterSkillTestReference")
                    .ToListAsync();
                Assert.Contains(id, references);
                Assert.True(await database.AuditLogs.AnyAsync(entry => entry.ObjectType == "Skill"
                    && entry.ObjectId == id.ToString() && entry.Action == "MasterDeactivated"));
            }
        }

        async Task<HttpResponseMessage> Send(HttpMethod method, string uri, string bearer,
            object? body = null, string? etag = null)
        {
            using var request = new HttpRequestMessage(method, uri);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            if (etag != null) request.Headers.IfMatch.ParseAdd(etag);
            if (body != null) request.Content = JsonContent.Create(body);
            return await client.SendAsync(request);
        }
    }

    private async Task<string> SignInAsync(HttpClient client, string role)
    {
        using var scope = sql.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<HireFlowUser>>();
        var email = $"masters-{Guid.NewGuid():N}@example.test";
        const string password = "master data test passphrase";
        var user = new HireFlowUser { Id = Guid.NewGuid(), Email = email, UserName = email, EmailConfirmed = true };
        Assert.True((await users.CreateAsync(user, password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        using var result = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        var response = await result.Content.ReadFromJsonAsync<JsonElement>();
        return response.GetProperty("accessToken").GetString()!;
    }
}
