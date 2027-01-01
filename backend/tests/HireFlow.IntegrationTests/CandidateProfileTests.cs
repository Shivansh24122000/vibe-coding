using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using HireFlow.Application.Authorization;
using HireFlow.Application.Candidates;
using HireFlow.Domain.Candidates;
using HireFlow.Domain.Organization;
using HireFlow.Infrastructure.Identity;
using HireFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HireFlow.IntegrationTests;

[Collection(SqlServerCollection.Name)]
public sealed class CandidateProfileTests(SqlServerFixture sql)
{
    [Fact]
    public async Task Candidate_can_update_own_profile_with_version_and_active_skills()
    {
        using var client = sql.Factory.CreateClient();
        var owner = await SignInAsync(client, AppRoles.Candidate);
        var other = await SignInAsync(client, AppRoles.Candidate);
        var staff = await SignInAsync(client, AppRoles.Recruiter);
        const string path = "/api/v1/candidates/me";

        using var anonymous = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using var forbidden = await Send(HttpMethod.Get, staff);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        using var initial = await Send(HttpMethod.Get, owner);
        Assert.Equal(HttpStatusCode.OK, initial.StatusCode);
        Assert.True(initial.Headers.CacheControl!.NoStore);
        var etag = initial.Headers.ETag!.Tag;
        var previous = (await initial.Content.ReadFromJsonAsync<CandidateProfileView>())!;
        Assert.Empty(previous.Education);
        Assert.Empty(previous.Experience);
        Assert.Empty(previous.Skills);

        long activeId;
        long inactiveId;
        using (var scope = sql.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            var active = new Skill { Name = "Profile SQL", NormalizedName = "PROFILE SQL" };
            var inactive = new Skill { Name = "Legacy tutorial", NormalizedName = "LEGACY TUTORIAL", IsActive = false };
            database.AddRange(active, inactive);
            await database.SaveChangesAsync();
            activeId = active.SkillId;
            inactiveId = inactive.SkillId;
        }

        var body = new CandidateProfileContent("  Updated Candidate  ", "+91 1234567890", "Bengaluru", "Developer",
            24, 125000m, "inr", 30, "https://example.test", null,
            [new("BSc", "Demo University", 2020)],
            [new("Demo Company", "Developer", new DateOnly(2021, 1, 1), new DateOnly(2023, 1, 1))], [activeId]);
        using var missing = await Send(HttpMethod.Put, owner, body);
        Assert.Equal((HttpStatusCode)428, missing.StatusCode);
        using var invalid = await Send(HttpMethod.Put, owner, body with { SkillIds = [inactiveId] }, etag);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var problem = await invalid.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(problem.GetProperty("errors").TryGetProperty("skillIds", out _));

        using var amended = await Send(HttpMethod.Put, owner, body, etag);
        Assert.Equal(HttpStatusCode.OK, amended.StatusCode);
        var updated = (await amended.Content.ReadFromJsonAsync<CandidateProfileView>())!;
        Assert.Equal(previous.CandidateId, updated.CandidateId);
        Assert.Equal("Updated Candidate", updated.FullName);
        Assert.Equal("INR", updated.Currency);
        Assert.Equal("BSc", Assert.Single(updated.Education).Degree);
        Assert.Equal(new DateOnly(2023, 1, 1), Assert.Single(updated.Experience).EndDate);
        Assert.Equal(activeId, Assert.Single(updated.Skills).SkillId);
        Assert.NotEqual(etag, amended.Headers.ETag!.Tag);
        using var stale = await Send(HttpMethod.Put, owner, body, etag);
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        using var isolated = await Send(HttpMethod.Put, other, body, amended.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.PreconditionFailed, isolated.StatusCode);
        using var otherResult = await Send(HttpMethod.Get, other);
        Assert.NotEqual(updated.CandidateId, (await otherResult.Content.ReadFromJsonAsync<CandidateProfileView>())!.CandidateId);

        using var cleared = await Send(HttpMethod.Put, owner,
            body with { Education = [], Experience = [], SkillIds = [] }, amended.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        var final = (await cleared.Content.ReadFromJsonAsync<CandidateProfileView>())!;
        Assert.Empty(final.Education);
        Assert.Empty(final.Experience);
        Assert.Empty(final.Skills);
        using var auditScope = sql.CreateScope();
        var store = auditScope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
        Assert.Equal(2, await store.AuditLogs.CountAsync(log => log.ObjectType == "CandidateProfile"
            && log.ObjectId == updated.CandidateId.ToString() && log.Action == "CandidateProfileUpdated"));

        async Task<HttpResponseMessage> Send(HttpMethod method, string token, CandidateProfileContent? content = null, string? version = null)
        {
            using var request = new HttpRequestMessage(method, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (version is not null) request.Headers.IfMatch.ParseAdd(version);
            if (content is not null) request.Content = JsonContent.Create(content);
            return await client.SendAsync(request);
        }
    }

    private async Task<string> SignInAsync(HttpClient client, string role)
    {
        using var scope = sql.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<HireFlowUser>>();
        var email = $"profile-{Guid.NewGuid():N}@example.test";
        const string password = "candidate profile test passphrase";
        var user = new HireFlowUser { Id = Guid.NewGuid(), Email = email, UserName = email, EmailConfirmed = true };
        Assert.True((await users.CreateAsync(user, password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        if (role == AppRoles.Candidate)
        {
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            database.Add(new CandidateProfile { UserId = user.Id, FullName = "Existing candidate" });
            await database.SaveChangesAsync();
        }

        using var response = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
    }
}
