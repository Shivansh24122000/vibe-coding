using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using HireFlow.API.Auth;
using HireFlow.Application.Authorization;
using HireFlow.Domain.Organization;
using HireFlow.Infrastructure.Identity;
using HireFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;

namespace HireFlow.IntegrationTests;

[Collection(SqlServerCollection.Name)]
public sealed class AuthorizationTests(SqlServerFixture sql)
{
    private const string DefaultPassword = "a long passphrase for tests";
    private const string VerificationSubject = "Verify your HireFlow email";
    private const string VerificationPrefix = "Verification token: ";

    [Fact]
    public async Task Auth_me_requires_authentication_and_returns_candidate_roles_permissions_and_scope()
    {
        using var client = sql.Factory.CreateClient();

        using (var anonymous = await client.GetAsync("/api/v1/auth/me"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            await AssertProblemCodeAsync(anonymous, "UNAUTHENTICATED");
        }

        var email = UniqueEmail();
        var userId = await RegisterVerifiedAsync(client, email);
        var token = await LoginAsync(client, email);

        using var response = await SendWithBearerAsync(client, HttpMethod.Get, "/api/v1/auth/me", token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = await ReadJsonAsync(response);
        var root = body.RootElement;
        Assert.Equal(userId, root.GetProperty("userId").GetGuid());
        Assert.Equal("Test Candidate", root.GetProperty("displayName").GetString());
        Assert.Equal(["Candidate"], ReadStrings(root.GetProperty("roles")));
        Assert.Equal(
            [
                PermissionCodes.ApplicationApply,
                PermissionCodes.CandidateDocumentRead,
                PermissionCodes.InterviewConfirm,
                PermissionCodes.OfferAccept,
            ],
            ReadStrings(root.GetProperty("permissions")));
        Assert.True(root.GetProperty("scope").GetProperty("candidateOnly").GetBoolean());

        var payload = DecodeJwtPayload(token);
        Assert.Equal(
            ReadStrings(root.GetProperty("permissions")),
            payload.GetProperty("perm").EnumerateArray().Select(value => value.GetString() ?? string.Empty).ToArray());
    }

    [Fact]
    public async Task Seeded_roles_and_permission_catalog_match_the_code_catalog()
    {
        using var scope = sql.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();

        var roles = await database.Roles.AsNoTracking().Select(role => role.Name!).ToListAsync();
        Assert.Equal(AppRoles.All.Order(StringComparer.Ordinal), roles.Order(StringComparer.Ordinal));

        var permissionCount = await database.Permissions.CountAsync();
        Assert.Equal(PermissionCatalog.Definitions.Count, permissionCount);

        var mappings = await (
                from mapping in database.RolePermissions
                join role in database.Roles on mapping.RoleId equals role.Id
                join permission in database.Permissions on mapping.PermissionId equals permission.PermissionId
                select new { Role = role.Name!, Permission = permission.Code })
            .ToListAsync();

        var expected = PermissionCatalog.RolePermissions
            .SelectMany(pair => pair.Value.Select(code => $"{pair.Key}|{code}"))
            .Order(StringComparer.Ordinal);
        Assert.Equal(expected, mappings.Select(item => $"{item.Role}|{item.Permission}").Order(StringComparer.Ordinal));

        var adminPermissions = mappings.Where(item => item.Role == AppRoles.Admin).Select(item => item.Permission).ToArray();
        Assert.DoesNotContain(PermissionCodes.OfferCompensationRead, adminPermissions);
        Assert.DoesNotContain(PermissionCodes.CandidateDocumentRead, adminPermissions);
    }

    [Fact]
    public async Task Staff_accounts_receive_permissions_from_all_assigned_roles_and_admin_has_no_salary_or_resume_access()
    {
        using var client = sql.Factory.CreateClient();

        var adminEmail = UniqueEmail();
        await CreateStaffAccountAsync(adminEmail, [AppRoles.Admin]);
        var adminToken = await LoginAsync(client, adminEmail);
        using (var adminMe = await SendWithBearerAsync(client, HttpMethod.Get, "/api/v1/auth/me", adminToken))
        {
            Assert.Equal(HttpStatusCode.OK, adminMe.StatusCode);
            using var body = await ReadJsonAsync(adminMe);
            var root = body.RootElement;
            Assert.Equal(["Admin"], ReadStrings(root.GetProperty("roles")));
            var permissions = ReadStrings(root.GetProperty("permissions"));
            Assert.Contains(PermissionCodes.UsersManage, permissions);
            Assert.Contains(PermissionCodes.RolesManage, permissions);
            Assert.DoesNotContain(PermissionCodes.OfferCompensationRead, permissions);
            Assert.DoesNotContain(PermissionCodes.CandidateDocumentRead, permissions);
            Assert.False(root.GetProperty("scope").GetProperty("candidateOnly").GetBoolean());
        }

        var recruiterEmail = UniqueEmail();
        var recruiterId = await CreateStaffAccountAsync(recruiterEmail, [AppRoles.Recruiter, AppRoles.Interviewer]);
        long departmentId;
        using (var scope = sql.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            var department = new Department { Code = "RECRUIT", Name = "Recruiting" };
            var designation = new Designation { Name = "Hiring Specialist" };
            database.AddRange(department, designation);
            await database.SaveChangesAsync();

            departmentId = department.DepartmentId;
            database.Add(new EmployeeProfile
            {
                UserId = recruiterId,
                DepartmentId = departmentId,
                DesignationId = designation.DesignationId,
                FullName = "Test Recruiter",
                EmployeeCode = "REC-001",
            });
            await database.SaveChangesAsync();
        }
        var recruiterToken = await LoginAsync(client, recruiterEmail);
        using (var recruiterMe = await SendWithBearerAsync(client, HttpMethod.Get, "/api/v1/auth/me", recruiterToken))
        {
            Assert.Equal(HttpStatusCode.OK, recruiterMe.StatusCode);
            using var body = await ReadJsonAsync(recruiterMe);
            var root = body.RootElement;
            Assert.Equal(["Interviewer", "Recruiter"], ReadStrings(root.GetProperty("roles")));
            Assert.Equal("Test Recruiter", root.GetProperty("displayName").GetString());
            Assert.Equal(departmentId, root.GetProperty("scope").GetProperty("departmentId").GetInt64());
            var permissions = ReadStrings(root.GetProperty("permissions"));
            Assert.Contains(PermissionCodes.OfferPrepare, permissions);
            Assert.Contains(PermissionCodes.OfferCompensationRead, permissions);
            Assert.Contains(PermissionCodes.CandidateDocumentRead, permissions);
            Assert.DoesNotContain(PermissionCodes.OfferApprove, permissions);
            Assert.DoesNotContain(PermissionCodes.UsersManage, permissions);
        }
    }

    [Fact]
    public async Task Permission_and_scoped_policies_default_deny_and_never_bypass_resource_scope_for_admin()
    {
        using var scope = sql.CreateScope();
        var authorization = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();
        var policyProvider = scope.ServiceProvider.GetRequiredService<IAuthorizationPolicyProvider>();

        Assert.Null(await policyProvider.GetPolicyAsync(AuthorizationPolicies.Permission("Not.A.Permission")));
        Assert.Null(await policyProvider.GetPolicyAsync(
            AuthorizationPolicies.ScopedPermission("CandidateDocument.Read", ResourceScopeKind.Workflow)));

        var adminWithoutPermission = Principal(
            AppRoles.Admin,
            PermissionCodes.UsersManage);
        Assert.False((await authorization.AuthorizeAsync(
            adminWithoutPermission,
            resource: null,
            AuthorizationPolicies.Permission(PermissionCodes.OfferCompensationRead))).Succeeded);

        var adminWithPermission = Principal(
            AppRoles.Admin,
            PermissionCodes.CandidateDocumentRead);
        var resource = new TestScopedResource
        {
            OwnerUserId = Guid.NewGuid(),
            AssignedRecruiterUserIds = [Guid.NewGuid()],
        };
        Assert.False((await authorization.AuthorizeAsync(
            adminWithPermission,
            resource,
            AuthorizationPolicies.ScopedPermission(
                PermissionCodes.CandidateDocumentRead, ResourceScopeKind.RecruiterAssignment))).Succeeded);

        var assignedRecruiterId = Guid.NewGuid();
        var assignedRecruiter = Principal(
            AppRoles.Recruiter,
            PermissionCodes.CandidateDocumentRead,
            userId: assignedRecruiterId);
        var assignedResource = new TestScopedResource { AssignedRecruiterUserIds = [assignedRecruiterId] };
        Assert.True((await authorization.AuthorizeAsync(
            assignedRecruiter,
            assignedResource,
            AuthorizationPolicies.ScopedPermission(
                PermissionCodes.CandidateDocumentRead, ResourceScopeKind.RecruiterAssignment))).Succeeded);

        var ownerCandidateId = Guid.NewGuid();
        var owner = Principal(
            AppRoles.Candidate,
            PermissionCodes.CandidateDocumentRead,
            userId: ownerCandidateId);
        var ownedResource = new TestScopedResource { OwnerUserId = ownerCandidateId };
        Assert.True((await authorization.AuthorizeAsync(
            owner,
            ownedResource,
            AuthorizationPolicies.ScopedPermission(
                PermissionCodes.CandidateDocumentRead, ResourceScopeKind.Ownership))).Succeeded);
        Assert.False((await authorization.AuthorizeAsync(
            adminWithoutPermission,
            new TestScopedResource { OwnerUserId = Guid.Empty },
            AuthorizationPolicies.ScopedPermission(
                PermissionCodes.CandidateDocumentRead, ResourceScopeKind.Ownership))).Succeeded);
    }

    private async Task<Guid> CreateStaffAccountAsync(string email, IReadOnlyList<string> roles)
    {
        using var scope = sql.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<HireFlowUser>>();
        var user = new HireFlowUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            IsActive = true,
            EmailConfirmed = true,
        };
        var created = await users.CreateAsync(user, DefaultPassword);
        Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(error => error.Description)));
        foreach (var role in roles)
        {
            var assigned = await users.AddToRoleAsync(user, role);
            Assert.True(assigned.Succeeded, string.Join("; ", assigned.Errors.Select(error => error.Description)));
        }

        return user.Id;
    }

    private async Task<Guid> RegisterVerifiedAsync(HttpClient client, string email)
    {
        using var registration = await client.PostAsJsonAsync("/api/v1/auth/register",
            new { email, password = DefaultPassword, fullName = "Test Candidate" });
        Assert.Equal(HttpStatusCode.Created, registration.StatusCode);
        using var body = await ReadJsonAsync(registration);
        var userId = body.RootElement.GetProperty("userId").GetGuid();
        var token = ReadTokenFromPickup(sql.Factory.StorageRoot, email, VerificationSubject, VerificationPrefix);
        using var verified = await client.PostAsJsonAsync("/api/v1/auth/verify-email", new { userId, token });
        Assert.Equal(HttpStatusCode.NoContent, verified.StatusCode);
        return userId;
    }

    private static async Task<string> LoginAsync(HttpClient client, string email)
    {
        using var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = DefaultPassword });
        if (login.StatusCode != HttpStatusCode.OK)
        {
            var failureBody = await login.Content.ReadAsStringAsync();
            Assert.Fail($"Login failed with {(int)login.StatusCode}: {failureBody}");
        }

        using var body = await ReadJsonAsync(login);
        return body.RootElement.GetProperty("accessToken").GetString()!;
    }

    private static Task<HttpResponseMessage> SendWithBearerAsync(
        HttpClient client, HttpMethod method, string path, string accessToken)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client.SendAsync(request);
    }

    private static ClaimsPrincipal Principal(string role, string permission, Guid? userId = null)
    {
        var identity = new ClaimsIdentity(
            [
                new Claim(AuthClaims.UserId, (userId ?? Guid.NewGuid()).ToString()),
                new Claim(AuthClaims.Role, role),
                new Claim(AuthClaims.Permission, permission),
            ],
            "Test");
        return new ClaimsPrincipal(identity);
    }

    private static string[] ReadStrings(JsonElement element) =>
        element.EnumerateArray().Select(value => value.GetString() ?? string.Empty).ToArray();

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync());

    private static async Task AssertProblemCodeAsync(HttpResponseMessage response, string expectedCode)
    {
        var raw = await response.Content.ReadAsStringAsync();
        Assert.True(
            string.Equals("application/problem+json", response.Content.Headers.ContentType?.MediaType, StringComparison.Ordinal),
            $"Expected application/problem+json, got '{response.Content.Headers.ContentType?.MediaType}' with body: {raw}");
        using var body = JsonDocument.Parse(raw);
        Assert.Equal(expectedCode, body.RootElement.GetProperty("code").GetString());
        Assert.Equal((int)response.StatusCode, body.RootElement.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(body.RootElement.GetProperty("traceId").GetString()));
    }

    private static string UniqueEmail() => $"authorization-{Guid.NewGuid():N}@example.test";

    private static JsonElement DecodeJwtPayload(string token)
    {
        var segments = token.Split('.');
        Assert.Equal(3, segments.Length);
        var payload = Encoding.UTF8.GetString(Convert.FromBase64String(PadBase64Url(segments[1])));
        using var document = JsonDocument.Parse(payload);
        return document.RootElement.Clone();
    }

    private static string PadBase64Url(string value)
    {
        var padded = value.Replace('-', '+').Replace('_', '/');
        return padded.Length % 4 == 0 ? padded : padded.PadRight(padded.Length + (4 - padded.Length % 4), '=');
    }

    private static string ReadTokenFromPickup(string storageRoot, string address, string subject, string tokenPrefix)
    {
        var pickup = Path.Combine(storageRoot, "email-pickup");
        foreach (var file in Directory.GetFiles(pickup, "*.eml").OrderByDescending(File.GetLastWriteTimeUtc))
        {
            using var message = MimeMessage.Load(file);
            if (!string.Equals(message.Subject, subject, StringComparison.Ordinal)
                || !message.To.Mailboxes.Any(recipient => recipient.Address == address))
            {
                continue;
            }

            var line = message.TextBody?.Split('\n').SingleOrDefault(candidate => candidate.StartsWith(tokenPrefix, StringComparison.Ordinal));
            if (line is not null)
            {
                return line[tokenPrefix.Length..].Trim();
            }
        }

        throw new Xunit.Sdk.XunitException($"No {subject} message was delivered to {address}.");
    }

    private sealed class TestScopedResource : IScopedResource
    {
        public Guid? OwnerUserId { get; init; }

        public IReadOnlyCollection<Guid> AssignedRecruiterUserIds { get; init; } = [];

        public long? DepartmentId { get; init; }

        public IReadOnlyCollection<Guid> PanelUserIds { get; init; } = [];

        public string? WorkflowState { get; init; }
    }
}
