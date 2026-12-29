using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using HireFlow.Application.Authorization;
using HireFlow.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace HireFlow.IntegrationTests;

[Collection(SqlServerCollection.Name)]
public sealed class RoleAdministrationTests(SqlServerFixture sql)
{
    [Fact]
    public async Task Role_edits_are_versioned_audited_and_invalidate_old_claims()
    {
        using var client = sql.Factory.CreateClient();
        var admin = await LoginAsync(client, AppRoles.Admin);
        var interviewer = await LoginAsync(client, AppRoles.Interviewer);
        using var list = await Send(HttpMethod.Get, "/api/v1/roles", admin.Token);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var roles = await list.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(6, roles.GetArrayLength());
        using var catalogResponse = await Send(HttpMethod.Get, "/api/v1/permissions", admin.Token);
        var catalog = (await catalogResponse.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray()
            .ToDictionary(item => item.GetProperty("code").GetString()!, item => item.GetProperty("id").GetInt32());
        var id = RoleId(AppRoles.Interviewer);
        var url = $"/api/v1/roles/{id}/permissions";
        using var detail = await Send(HttpMethod.Get, url, admin.Token);
        var etag = detail.Headers.ETag!.Tag;
        var original = ReadIds(await detail.Content.ReadFromJsonAsync<JsonElement>());
        var target = original.Except([catalog[PermissionCodes.ReportRead]]).Append(catalog[PermissionCodes.MastersRead]).ToArray();

        using var denied = await Send(HttpMethod.Put, url, interviewer.Token, target, etag);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var missing = await Send(HttpMethod.Put, url, admin.Token, target);
        Assert.Equal((HttpStatusCode)428, missing.StatusCode);
        using var escalation = await Send(HttpMethod.Put, url, admin.Token,
            target.Append(catalog[PermissionCodes.UsersManage]).ToArray(), etag);
        Assert.Equal(HttpStatusCode.BadRequest, escalation.StatusCode);
        var adminUrl = $"/api/v1/roles/{RoleId(AppRoles.Admin)}/permissions";
        using var adminRole = await Send(HttpMethod.Get, adminUrl, admin.Token);
        var adminIds = ReadIds(await adminRole.Content.ReadFromJsonAsync<JsonElement>());
        using var lockout = await Send(HttpMethod.Put, adminUrl, admin.Token,
            adminIds.Except([catalog[PermissionCodes.RolesManage]]).ToArray(), adminRole.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.BadRequest, lockout.StatusCode);
        var candidateUrl = $"/api/v1/roles/{RoleId(AppRoles.Candidate)}/permissions";
        using var candidate = await Send(HttpMethod.Get, candidateUrl, admin.Token);
        using var elevated = await Send(HttpMethod.Put, candidateUrl, admin.Token,
            [catalog[PermissionCodes.UsersRead]], candidate.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.BadRequest, elevated.StatusCode);

        using var update = await Send(HttpMethod.Put, url, admin.Token, target, etag);
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var changedTag = update.Headers.ETag!.Tag;
        Assert.NotEqual(etag, changedTag);
        try
        {
            using var stale = await Send(HttpMethod.Put, url, admin.Token, original, etag);
            Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
            using var staleAccess = await Send(HttpMethod.Get, "/api/v1/auth/me", interviewer.Token);
            Assert.Equal(HttpStatusCode.Unauthorized, staleAccess.StatusCode);
            using var refresh = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/refresh");
            refresh.Headers.TryAddWithoutValidation("Origin", "http://localhost");
            refresh.Headers.TryAddWithoutValidation("Cookie", interviewer.Cookies);
            refresh.Headers.TryAddWithoutValidation("X-CSRF-Token", interviewer.Csrf);
            using var refreshed = await client.SendAsync(refresh);
            Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
            var token = (await refreshed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
            using var profile = await Send(HttpMethod.Get, "/api/v1/auth/me", token);
            var permissions = (await profile.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("permissions")
                .EnumerateArray().Select(item => item.GetString()).ToArray();
            Assert.Contains(PermissionCodes.MastersRead, permissions);
            Assert.DoesNotContain(PermissionCodes.ReportRead, permissions);
            using var noChange = await Send(HttpMethod.Put, url, admin.Token, target, changedTag);
            Assert.Equal(changedTag, noChange.Headers.ETag!.Tag);

            using var history = await Send(HttpMethod.Get, $"/api/v1/roles/{id}/permission-history", admin.Token);
            Assert.Equal(HttpStatusCode.OK, history.StatusCode);
            var entries = (await history.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items").EnumerateArray().ToArray();
            Assert.Equal(2, entries.Length);
            Assert.Contains(entries, row => row.GetProperty("permissionCode").GetString() == PermissionCodes.MastersRead
                && row.GetProperty("granted").GetBoolean());
            Assert.Contains(entries, row => row.GetProperty("permissionCode").GetString() == PermissionCodes.ReportRead
                && !row.GetProperty("granted").GetBoolean());
            Assert.All(entries, row => Assert.Equal(admin.UserId, row.GetProperty("actorUserId").GetGuid()));
        }
        finally
        {
            using var reset = await Send(HttpMethod.Put, url, admin.Token, original, changedTag);
            Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        }

        Guid RoleId(string name) => roles.EnumerateArray()
            .Single(role => role.GetProperty("name").GetString() == name).GetProperty("id").GetGuid();

        async Task<HttpResponseMessage> Send(HttpMethod method, string uri, string token, int[]? ids = null, string? revision = null)
        {
            using var request = new HttpRequestMessage(method, uri);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (revision != null) request.Headers.IfMatch.ParseAdd(revision);
            if (ids != null) request.Content = JsonContent.Create(new { permissionIds = ids });
            return await client.SendAsync(request);
        }
    }

    private static int[] ReadIds(JsonElement value) =>
        value.GetProperty("permissionIds").EnumerateArray().Select(id => id.GetInt32()).ToArray();

    private async Task<(Guid UserId, string Token, string Cookies, string Csrf)> LoginAsync(HttpClient client, string role)
    {
        using var scope = sql.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<HireFlowUser>>();
        var email = $"roles-{Guid.NewGuid():N}@example.test";
        const string password = "role editor test passphrase";
        var user = new HireFlowUser { Id = Guid.NewGuid(), Email = email, UserName = email, EmailConfirmed = true };
        Assert.True((await users.CreateAsync(user, password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        using var response = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var token = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
        var cookies = response.Headers.GetValues("Set-Cookie").Select(value => value.Split(';', 2)[0]).ToArray();
        const string prefix = "hf_csrf=";
        var csrf = cookies.Single(value => value.StartsWith(prefix, StringComparison.Ordinal))[prefix.Length..];
        return (user.Id, token, string.Join("; ", cookies), Uri.UnescapeDataString(csrf));
    }
}
