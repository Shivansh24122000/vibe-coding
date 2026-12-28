using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using HireFlow.API.Auth;
using HireFlow.API.Configuration;
using HireFlow.Application.Auth;
using HireFlow.Application.Authorization;
using HireFlow.Infrastructure.Identity;
using HireFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MimeKit;

namespace HireFlow.IntegrationTests;

/// <summary>
/// HF-304 negative authentication and authorization matrix for TC-01, TC-02, TC-03, TC-04 and
/// TC-07. TC-05 and TC-06 need requisition/job/candidate endpoints that arrive in later slices;
/// the browser-level TC-01 flow is completed by the Playwright suite in HF-1301.
/// </summary>
[Collection(SqlServerCollection.Name)]
public sealed class NegativeAuthTests(SqlServerFixture sql)
{
    private const string DefaultPassword = "a long passphrase for tests";
    private const string VerificationSubject = "Verify your HireFlow email";
    private const string ResetSubject = "Reset your HireFlow password";
    private const string VerificationPrefix = "Verification token: ";
    private const string ResetPrefix = "Password reset token: ";
    private const string SameOrigin = "http://localhost";
    private const string TestSigningKey = "integration-test-signing-key-not-a-secret-0123456789";

    [Fact]
    public async Task TC01_register_verify_and_sign_in_creates_a_verified_candidate_only_session()
    {
        using var client = sql.Factory.CreateClient();
        var email = UniqueEmail();

        using (var registration = await client.PostAsJsonAsync("/api/v1/auth/register",
            new { email, password = DefaultPassword, fullName = "Test Candidate" }))
        {
            Assert.Equal(HttpStatusCode.Created, registration.StatusCode);
            using var body = await ReadJsonAsync(registration);
            var userId = body.RootElement.GetProperty("userId").GetGuid();
            Assert.NotEqual(Guid.Empty, userId);

            using (var unverifiedLogin = await client.PostAsJsonAsync("/api/v1/auth/login",
                new { email, password = DefaultPassword }))
            {
                Assert.Equal(HttpStatusCode.Unauthorized, unverifiedLogin.StatusCode);
                await AssertProblemCodeAsync(unverifiedLogin, "INVALID_CREDENTIALS");
            }

            var token = ReadTokenFromPickup(sql.Factory.StorageRoot, email, VerificationSubject, VerificationPrefix);
            using (var verified = await client.PostAsJsonAsync("/api/v1/auth/verify-email", new { userId, token }))
            {
                Assert.Equal(HttpStatusCode.NoContent, verified.StatusCode);
            }

            using var login = await client.PostAsJsonAsync("/api/v1/auth/login",
                new { email, password = DefaultPassword });
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
            using var loginBody = await ReadJsonAsync(login);
            var user = loginBody.RootElement.GetProperty("user");
            Assert.Equal(userId, user.GetProperty("userId").GetGuid());
            Assert.Equal(["Candidate"], ReadStrings(user.GetProperty("roles")));
            Assert.False(loginBody.RootElement.TryGetProperty("token", out _));

            var accessToken = loginBody.RootElement.GetProperty("accessToken").GetString()!;
            var payload = DecodeJwtPayload(accessToken);
            Assert.Equal("Candidate", payload.GetProperty("role").GetString());

            using var me = await SendWithBearerAsync(client, HttpMethod.Get, "/api/v1/auth/me", accessToken);
            Assert.Equal(HttpStatusCode.OK, me.StatusCode);
            using var meBody = await ReadJsonAsync(me);
            var root = meBody.RootElement;
            Assert.Equal(["Candidate"], ReadStrings(root.GetProperty("roles")));
            Assert.Equal(
                payload.GetProperty("perm").EnumerateArray().Select(value => value.GetString() ?? string.Empty).ToArray(),
                ReadStrings(root.GetProperty("permissions")));
            Assert.True(root.GetProperty("scope").GetProperty("candidateOnly").GetBoolean());

            using var scope = sql.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<HireFlowUser>>();
            var entity = await users.FindByIdAsync(userId.ToString());
            Assert.NotNull(entity);
            Assert.True(await users.IsEmailConfirmedAsync(entity));
            Assert.Equal(["Candidate"], await users.GetRolesAsync(entity));
        }
    }

    [Fact]
    public async Task TC02_lockout_throttle_and_generic_reset_resist_enumeration_and_bruteforce()
    {
        using var client = sql.Factory.CreateClient();
        var knownEmail = UniqueEmail();
        var userId = await RegisterVerifiedAsync(client, knownEmail);
        var unknownEmail = UniqueEmail();

        using (var unknown = await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new { email = unknownEmail }))
        using (var known = await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new { email = knownEmail }))
        {
            Assert.Equal(HttpStatusCode.Accepted, unknown.StatusCode);
            Assert.Equal(HttpStatusCode.Accepted, known.StatusCode);
            var unknownBody = await unknown.Content.ReadAsStringAsync();
            var knownBody = await known.Content.ReadAsStringAsync();
            Assert.Equal(string.Empty, unknownBody);
            Assert.Equal(unknownBody, knownBody);
            Assert.Equal(unknown.Content.Headers.ContentType, known.Content.Headers.ContentType);
        }

        Assert.Equal(0, ResetEmailCount(unknownEmail));
        Assert.Equal(1, ResetEmailCount(knownEmail));

        for (var attempt = 1; attempt <= 4; attempt++)
        {
            using var wrong = await client.PostAsJsonAsync("/api/v1/auth/login",
                new { email = knownEmail, password = $"wrong passphrase attempt {attempt} value" });
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
            await AssertProblemCodeAsync(wrong, "INVALID_CREDENTIALS");
        }

        using (var locked = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { email = knownEmail, password = "wrong passphrase attempt 5 value" }))
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, locked.StatusCode);
            await AssertProblemCodeAsync(locked, "ACCOUNT_LOCKED");
        }

        using (var correctWhileLocked = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { email = knownEmail, password = DefaultPassword }))
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, correctWhileLocked.StatusCode);
            await AssertProblemCodeAsync(correctWhileLocked, "ACCOUNT_LOCKED");
        }

        using (var scope = sql.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            var user = await database.Users.AsNoTracking().SingleAsync(candidate => candidate.Id == userId);
            Assert.NotNull(user.LockoutEnd);
            Assert.True(user.LockoutEnd > DateTimeOffset.UtcNow);
        }

        var overrides = new Dictionary<string, string?>
        {
            ["Auth:RateLimit:PermitLimit"] = "2",
            ["Auth:RateLimit:WindowSeconds"] = "60",
            ["Auth:RateLimit:PasswordResetPermitLimit"] = "2",
            ["Auth:RateLimit:PasswordResetWindowSeconds"] = "60",
        };
        await using var throttledFactory = new HireFlowWebApplicationFactory(
            sql.ConnectionString, sql.Factory.StorageRoot, overrides);
        using var throttledClient = throttledFactory.CreateClient();

        for (var attempt = 1; attempt <= 2; attempt++)
        {
            using var login = await throttledClient.PostAsJsonAsync("/api/v1/auth/login",
                new { email = UniqueEmail(), password = DefaultPassword });
            Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
        }

        using (var throttled = await throttledClient.PostAsJsonAsync("/api/v1/auth/login",
            new { email = UniqueEmail(), password = DefaultPassword }))
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, throttled.StatusCode);
            await AssertProblemCodeAsync(throttled, "TOO_MANY_REQUESTS");
        }
    }

    [Fact]
    public async Task TC03_refresh_replay_revokes_the_family_and_deactivated_users_are_denied()
    {
        using var client = CreateCookieClient();
        var email = UniqueEmail();
        await RegisterVerifiedAsync(client, email);
        using var login = await LoginAsync(client, email);
        var initial = SessionCookies.From(login);
        using var loginBody = await ReadJsonAsync(login);
        var initialAccess = loginBody.RootElement.GetProperty("accessToken").GetString()!;
        var familyId = DecodeJwtPayload(initialAccess).GetProperty("sid").GetGuid();

        SessionCookies rotated;
        using (var refreshed = await RefreshAsync(client, initial))
        {
            Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
            rotated = SessionCookies.From(refreshed);
        }

        using (var replay = await RefreshAsync(client, initial))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);
            await AssertProblemCodeAsync(replay, "INVALID_REFRESH_TOKEN");
        }

        using (var scope = sql.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            var rows = await database.RefreshTokens.AsNoTracking()
                .Where(token => token.FamilyId == familyId)
                .ToListAsync();
            Assert.NotEmpty(rows);
            Assert.All(rows, row => Assert.NotNull(row.RevokedAtUtc));
        }

        using (var newestRefresh = await RefreshAsync(client, rotated))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, newestRefresh.StatusCode);
            await AssertProblemCodeAsync(newestRefresh, "INVALID_REFRESH_TOKEN");
        }

        using (var revokedAccess = await SendWithBearerAsync(client, HttpMethod.Get, "/api/v1/auth/me", initialAccess))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, revokedAccess.StatusCode);
            await AssertProblemCodeAsync(revokedAccess, "UNAUTHENTICATED");
        }

        var disabledEmail = UniqueEmail();
        var disabledUserId = await RegisterVerifiedAsync(client, disabledEmail);
        using var disabledLogin = await LoginAsync(client, disabledEmail);
        var disabledSession = SessionCookies.From(disabledLogin);
        using var disabledBody = await ReadJsonAsync(disabledLogin);
        var disabledAccess = disabledBody.RootElement.GetProperty("accessToken").GetString()!;

        using (var scope = sql.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            var user = await database.Users.SingleAsync(candidate => candidate.Id == disabledUserId);
            user.IsActive = false;
            await database.SaveChangesAsync();
        }

        using (var disabledRefresh = await RefreshAsync(client, disabledSession))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, disabledRefresh.StatusCode);
            await AssertProblemCodeAsync(disabledRefresh, "INVALID_REFRESH_TOKEN");
        }

        using (var disabledMe = await SendWithBearerAsync(client, HttpMethod.Get, "/api/v1/auth/me", disabledAccess))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, disabledMe.StatusCode);
            await AssertProblemCodeAsync(disabledMe, "UNAUTHENTICATED");
        }

        using (var disabledRelogin = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { email = disabledEmail, password = DefaultPassword }))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, disabledRelogin.StatusCode);
            await AssertProblemCodeAsync(disabledRelogin, "INVALID_CREDENTIALS");
        }
    }

    [Fact]
    public async Task TC04_candidate_registration_cannot_escalate_to_admin_and_forged_or_expired_tokens_are_rejected()
    {
        using var client = sql.Factory.CreateClient();
        var email = UniqueEmail();
        var userId = await RegisterAsync(client, email, new
        {
            email,
            password = DefaultPassword,
            fullName = "Test Candidate",
            role = "Admin",
            roles = new[] { AppRoles.Admin, AppRoles.HrHead },
            isAdmin = true,
        });
        await VerifyAsync(client, userId, email);

        using var login = await LoginAsync(client, email);
        using var loginBody = await ReadJsonAsync(login);
        var accessToken = loginBody.RootElement.GetProperty("accessToken").GetString()!;
        var payload = DecodeJwtPayload(accessToken);
        Assert.Equal("Candidate", payload.GetProperty("role").GetString());
        var permissions = payload.GetProperty("perm").EnumerateArray()
            .Select(value => value.GetString() ?? string.Empty)
            .ToArray();
        Assert.Equal(
            PermissionCatalog.RolePermissions[AppRoles.Candidate].Order(StringComparer.Ordinal).ToArray(),
            permissions);
        Assert.DoesNotContain(PermissionCodes.UsersManage, permissions);
        Assert.DoesNotContain(PermissionCodes.RolesManage, permissions);
        Assert.DoesNotContain(PermissionCodes.OfferApprove, permissions);

        using (var me = await SendWithBearerAsync(client, HttpMethod.Get, "/api/v1/auth/me", accessToken))
        {
            Assert.Equal(HttpStatusCode.OK, me.StatusCode);
            using var meBody = await ReadJsonAsync(me);
            Assert.Equal(["Candidate"], ReadStrings(meBody.RootElement.GetProperty("roles")));
        }

        using (var scope = sql.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<HireFlowUser>>();
            var entity = await users.FindByIdAsync(userId.ToString());
            Assert.NotNull(entity);
            Assert.Equal(["Candidate"], await users.GetRolesAsync(entity));

            var authorization = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();
            var claims = new List<Claim>
            {
                new(AuthClaims.UserId, userId.ToString()),
                new(AuthClaims.Role, payload.GetProperty("role").GetString()!),
            };
            claims.AddRange(permissions.Select(permission => new Claim(AuthClaims.Permission, permission)));
            var candidatePrincipal = new ClaimsPrincipal(new ClaimsIdentity(claims, "TestBearer"));

            Assert.False((await authorization.AuthorizeAsync(
                candidatePrincipal, resource: null, AuthorizationPolicies.Permission(PermissionCodes.UsersManage))).Succeeded);
            Assert.False((await authorization.AuthorizeAsync(
                candidatePrincipal, resource: null, AuthorizationPolicies.Permission(PermissionCodes.RolesManage))).Succeeded);
            Assert.True((await authorization.AuthorizeAsync(
                candidatePrincipal, resource: null, AuthorizationPolicies.Permission(PermissionCodes.ApplicationApply))).Succeeded);
        }

        var segments = accessToken.Split('.');
        var alteredSignature = (segments[2][0] == 'A' ? 'B' : 'A') + segments[2][1..];
        var tamperedToken = $"{segments[0]}.{segments[1]}.{alteredSignature}";
        using (var tampered = await SendWithBearerAsync(client, HttpMethod.Get, "/api/v1/auth/me", tamperedToken))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, tampered.StatusCode);
            await AssertProblemCodeAsync(tampered, "UNAUTHENTICATED");
        }

        var familyId = payload.GetProperty("sid").GetGuid();
        var expiredAccount = new AuthenticatedAccount(
            userId,
            email,
            "Test Candidate",
            [AppRoles.Candidate],
            permissions,
            payload.GetProperty(AuthClaims.SecurityStamp).GetString()!);
        var expiredIssuer = new JwtTokenIssuer(
            Options.Create(new AuthOptions
            {
                Issuer = "HireFlow.Tests",
                Audience = "HireFlow.Tests",
                SigningKey = TestSigningKey,
                AccessMinutes = 10,
            }),
            new FixedTimeProvider(DateTimeOffset.UtcNow.AddMinutes(-30)));
        var expiredToken = expiredIssuer.Issue(expiredAccount, familyId).AccessToken;
        using (var expired = await SendWithBearerAsync(client, HttpMethod.Get, "/api/v1/auth/me", expiredToken))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);
            await AssertProblemCodeAsync(expired, "UNAUTHENTICATED");
        }
    }

    [Fact]
    public async Task TC07_cross_origin_or_missing_csrf_refresh_and_logout_are_rejected_without_revoking_the_session()
    {
        using var client = CreateCookieClient();
        var email = UniqueEmail();
        await RegisterVerifiedAsync(client, email);
        using var login = await LoginAsync(client, email);
        var session = SessionCookies.From(login);

        using (var crossOriginRefresh = await RefreshAsync(client, session, origin: "https://evil.example"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, crossOriginRefresh.StatusCode);
            await AssertProblemCodeAsync(crossOriginRefresh, "CSRF_ORIGIN_INVALID");
        }

        using (var missingOriginRefresh = await RefreshAsync(client, session, origin: null))
        {
            Assert.Equal(HttpStatusCode.Forbidden, missingOriginRefresh.StatusCode);
            await AssertProblemCodeAsync(missingOriginRefresh, "CSRF_ORIGIN_INVALID");
        }

        using (var missingCsrfRefresh = await RefreshAsync(client, session, includeCsrfHeader: false))
        {
            Assert.Equal(HttpStatusCode.Forbidden, missingCsrfRefresh.StatusCode);
            await AssertProblemCodeAsync(missingCsrfRefresh, "CSRF_INVALID");
        }

        using (var wrongCsrfRefresh = await RefreshAsync(client, session, csrfHeader: "forged-csrf-token"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, wrongCsrfRefresh.StatusCode);
            await AssertProblemCodeAsync(wrongCsrfRefresh, "CSRF_INVALID");
        }

        SessionCookies rotated;
        using (var legitimateRefresh = await RefreshAsync(client, session))
        {
            Assert.Equal(HttpStatusCode.OK, legitimateRefresh.StatusCode);
            rotated = SessionCookies.From(legitimateRefresh);
        }

        using (var crossOriginLogout = await LogoutAsync(client, rotated, origin: "https://evil.example"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, crossOriginLogout.StatusCode);
            await AssertProblemCodeAsync(crossOriginLogout, "CSRF_ORIGIN_INVALID");
        }

        using (var missingCsrfLogout = await LogoutAsync(client, rotated, includeCsrfHeader: false))
        {
            Assert.Equal(HttpStatusCode.Forbidden, missingCsrfLogout.StatusCode);
            await AssertProblemCodeAsync(missingCsrfLogout, "CSRF_INVALID");
        }

        SessionCookies latest;
        using (var stillValid = await RefreshAsync(client, rotated))
        {
            Assert.Equal(HttpStatusCode.OK, stillValid.StatusCode);
            latest = SessionCookies.From(stillValid);
        }

        using var logout = await LogoutAsync(client, latest);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
    }

    private HttpClient CreateCookieClient() =>
        sql.Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = false,
            AllowAutoRedirect = false,
        });

    private static string UniqueEmail() => $"negative-auth-{Guid.NewGuid():N}@example.test";

    private async Task<Guid> RegisterAsync(HttpClient client, string email, object? payload = null)
    {
        using var registration = await client.PostAsJsonAsync("/api/v1/auth/register",
            payload ?? new { email, password = DefaultPassword, fullName = "Test Candidate" });
        Assert.Equal(HttpStatusCode.Created, registration.StatusCode);
        using var body = await ReadJsonAsync(registration);
        return body.RootElement.GetProperty("userId").GetGuid();
    }

    private async Task<Guid> RegisterVerifiedAsync(HttpClient client, string email)
    {
        var userId = await RegisterAsync(client, email);
        await VerifyAsync(client, userId, email);
        return userId;
    }

    private async Task VerifyAsync(HttpClient client, Guid userId, string email)
    {
        var token = ReadTokenFromPickup(sql.Factory.StorageRoot, email, VerificationSubject, VerificationPrefix);
        using var verified = await client.PostAsJsonAsync("/api/v1/auth/verify-email", new { userId, token });
        Assert.Equal(HttpStatusCode.NoContent, verified.StatusCode);
    }

    private static Task<HttpResponseMessage> LoginAsync(HttpClient client, string email) =>
        client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = DefaultPassword });

    private static Task<HttpResponseMessage> RefreshAsync(
        HttpClient client,
        SessionCookies session,
        string? origin = SameOrigin,
        string? csrfHeader = null,
        bool includeCsrfHeader = true)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/refresh");
        ApplySession(request, session, origin, csrfHeader ?? session.Csrf, includeCsrfHeader);
        return client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> LogoutAsync(
        HttpClient client,
        SessionCookies session,
        string? origin = SameOrigin,
        string? csrfHeader = null,
        bool includeCsrfHeader = true)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/logout");
        ApplySession(request, session, origin, csrfHeader ?? session.Csrf, includeCsrfHeader);
        return client.SendAsync(request);
    }

    private static void ApplySession(
        HttpRequestMessage request, SessionCookies session, string? origin, string? csrfHeader, bool includeCsrfHeader)
    {
        var cookieParts = new List<string>();
        if (!string.IsNullOrEmpty(session.Refresh))
        {
            cookieParts.Add($"hf_refresh={session.Refresh}");
        }

        if (!string.IsNullOrEmpty(session.Csrf))
        {
            cookieParts.Add($"hf_csrf={session.Csrf}");
        }

        if (cookieParts.Count > 0)
        {
            request.Headers.TryAddWithoutValidation("Cookie", string.Join("; ", cookieParts));
        }

        if (!string.IsNullOrWhiteSpace(origin))
        {
            request.Headers.TryAddWithoutValidation("Origin", origin);
        }

        if (includeCsrfHeader && csrfHeader is not null)
        {
            request.Headers.TryAddWithoutValidation("X-CSRF-Token", csrfHeader);
        }
    }

    private static Task<HttpResponseMessage> SendWithBearerAsync(
        HttpClient client, HttpMethod method, string path, string accessToken)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client.SendAsync(request);
    }

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync());

    private static string[] ReadStrings(JsonElement element) =>
        element.EnumerateArray().Select(value => value.GetString() ?? string.Empty).ToArray();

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
        if (!Directory.Exists(pickup))
        {
            throw new Xunit.Sdk.XunitException("The local email pickup directory does not exist.");
        }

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

    private int ResetEmailCount(string address)
    {
        var pickup = Path.Combine(sql.Factory.StorageRoot, "email-pickup");
        if (!Directory.Exists(pickup))
        {
            return 0;
        }

        var count = 0;
        foreach (var file in Directory.GetFiles(pickup, "*.eml"))
        {
            using var message = MimeMessage.Load(file);
            if (string.Equals(message.Subject, ResetSubject, StringComparison.Ordinal)
                && message.To.Mailboxes.Any(recipient => recipient.Address == address))
            {
                count++;
            }
        }

        return count;
    }

    private sealed record SessionCookies(
        string Refresh,
        string Csrf,
        IReadOnlyDictionary<string, string> SetCookieHeaders)
    {
        public static SessionCookies From(HttpResponseMessage response)
        {
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (response.Headers.TryGetValues("Set-Cookie", out var values))
            {
                foreach (var raw in values)
                {
                    var firstSegment = raw.Split(';', 2)[0];
                    var separator = firstSegment.IndexOf('=');
                    if (separator <= 0)
                    {
                        continue;
                    }

                    var name = firstSegment[..separator].Trim();
                    var value = firstSegment[(separator + 1)..].Trim();
                    headers[name] = raw;
                }
            }

            return new SessionCookies(
                Value(headers, "hf_refresh"),
                Value(headers, "hf_csrf"),
                headers);
        }

        private static string Value(IReadOnlyDictionary<string, string> headers, string name)
        {
            if (!headers.TryGetValue(name, out var raw))
            {
                return string.Empty;
            }

            var firstSegment = raw.Split(';', 2)[0];
            var separator = firstSegment.IndexOf('=');
            return separator < 0 ? string.Empty : firstSegment[(separator + 1)..].Trim();
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
