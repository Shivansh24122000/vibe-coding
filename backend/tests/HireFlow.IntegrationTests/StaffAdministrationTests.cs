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
using MimeKit;

namespace HireFlow.IntegrationTests;

[Collection(SqlServerCollection.Name)]
public sealed class StaffAdministrationTests(SqlServerFixture sql)
{
    [Fact]
    public async Task Staff_invitation_and_management_require_permissions_and_revoke_sessions()
    {
        using var client = sql.Factory.CreateClient();
        var tag = Guid.NewGuid().ToString("N");
        var adminEmail = $"admin-{tag}@example.test";
        var readerEmail = $"reader-{tag}@example.test";
        const string password = "integration staff passphrase";
        long departmentId;
        long designationId;

        using (var scope = sql.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<HireFlowUser>>();
            foreach (var (address, role) in new[] { (adminEmail, AppRoles.Admin), (readerEmail, AppRoles.Recruiter) })
            {
                var user = new HireFlowUser { Id = Guid.NewGuid(), Email = address, UserName = address, EmailConfirmed = true };
                Assert.True((await users.CreateAsync(user, password)).Succeeded);
                Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
            }

            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            var department = new Department { Name = "Staff tests", Code = tag };
            var designation = new Designation { Name = $"Staff test {tag}" };
            database.AddRange(department, designation);
            await database.SaveChangesAsync();
            departmentId = department.DepartmentId;
            designationId = designation.DesignationId;
        }

        var admin = await Login(adminEmail);
        var reader = await Login(readerEmail);
        var email = $"invite-{tag}@example.test";
        var employeeProfile = new { fullName = "Invited Employee", employeeCode = tag, departmentId, designationId };
        var createBody = new { email, employeeProfile, roles = new[] { AppRoles.Recruiter, AppRoles.Interviewer } };

        using var denied = await Send(HttpMethod.Post, "/api/v1/users", reader, createBody);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        using var created = await Send(HttpMethod.Post, "/api/v1/users", admin, createBody);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var account = await created.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(account.GetProperty("emailConfirmed").GetBoolean());
        Assert.False(account.TryGetProperty("passwordHash", out _));
        var userId = account.GetProperty("userId").GetGuid();
        var url = $"/api/v1/users/{userId}";
        var initialTag = created.Headers.ETag!.Tag;

        using var pendingLogin = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        Assert.Equal(HttpStatusCode.Unauthorized, pendingLogin.StatusCode);
        var invitation = ReadInvitation(email);
        var acceptance = new { userId, token = invitation, password };
        using var accepted = await client.PostAsJsonAsync("/api/v1/auth/accept-invitation", acceptance);
        Assert.Equal(HttpStatusCode.NoContent, accepted.StatusCode);
        using var replay = await client.PostAsJsonAsync("/api/v1/auth/accept-invitation", acceptance);
        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);

        var staff = await Login(email);
        using var detail = await Send(HttpMethod.Get, url, admin);
        var updateBody = new { employeeProfile, roles = new[] { AppRoles.Manager } };
        using var deniedUpdate = await Send(HttpMethod.Put, url, reader, updateBody, detail.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.Forbidden, deniedUpdate.StatusCode);
        using var stale = await Send(HttpMethod.Put, url, admin, updateBody, initialTag);
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        using var updated = await Send(HttpMethod.Put, url, admin, updateBody, detail.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        using var oldAccess = await Send(HttpMethod.Get, "/api/v1/auth/me", staff);
        Assert.Equal(HttpStatusCode.Unauthorized, oldAccess.StatusCode);

        staff = await Login(email);
        using var revoked = await Send(HttpMethod.Post, url + "/revoke-sessions", admin);
        Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
        using var revokedAccess = await Send(HttpMethod.Get, "/api/v1/auth/me", staff);
        Assert.Equal(HttpStatusCode.Unauthorized, revokedAccess.StatusCode);

        staff = await Login(email);
        using var current = await Send(HttpMethod.Get, url, admin);
        using var deactivated = await Send(HttpMethod.Patch, url + "/status", admin,
            new { isActive = false }, current.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);
        using var disabled = await Send(HttpMethod.Get, "/api/v1/auth/me", staff);
        Assert.Equal(HttpStatusCode.Unauthorized, disabled.StatusCode);
        using var blocked = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        Assert.Equal(HttpStatusCode.Unauthorized, blocked.StatusCode);
        using var reactivated = await Send(HttpMethod.Patch, url + "/status", admin,
            new { isActive = true }, deactivated.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.OK, reactivated.StatusCode);
        Assert.NotEmpty(await Login(email));

        using var auditScope = sql.CreateScope();
        var audit = auditScope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
        var actions = await audit.AuditLogs.Where(entry => entry.ObjectType == "User" && entry.ObjectId == userId.ToString())
            .Select(entry => entry.Action).ToListAsync();
        Assert.Contains("StaffCreated", actions);
        Assert.Contains("StaffInvitationAccepted", actions);
        Assert.Contains("StaffRolesChanged", actions);
        Assert.Contains("StaffSessionsRevoked", actions);
        Assert.Equal(2, actions.Count(action => action == "StaffStatusChanged"));

        async Task<string> Login(string address)
        {
            using var response = await client.PostAsJsonAsync("/api/v1/auth/login", new { email = address, password });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            return body.GetProperty("accessToken").GetString()!;
        }

        async Task<HttpResponseMessage> Send(HttpMethod method, string path, string bearer, object? body = null, string? etag = null)
        {
            using var request = new HttpRequestMessage(method, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            if (etag != null) request.Headers.IfMatch.ParseAdd(etag);
            if (body != null) request.Content = JsonContent.Create(body);
            return await client.SendAsync(request);
        }
    }

    private string ReadInvitation(string address)
    {
        const string prefix = "Invitation token: ";
        foreach (var path in Directory.GetFiles(Path.Combine(sql.Factory.StorageRoot, "email-pickup"), "*.eml"))
        {
            using var message = MimeMessage.Load(path);
            if (!message.To.Mailboxes.Any(recipient => recipient.Address == address)) continue;
            var line = message.TextBody!.Split('\n').Single(value => value.StartsWith(prefix, StringComparison.Ordinal));
            return line[prefix.Length..].Trim();
        }

        throw new InvalidOperationException("The staff invitation was not delivered.");
    }
}
