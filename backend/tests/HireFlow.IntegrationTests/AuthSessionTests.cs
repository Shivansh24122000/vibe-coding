using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HireFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;

namespace HireFlow.IntegrationTests;

[Collection(SqlServerCollection.Name)]
public sealed class AuthSessionTests(SqlServerFixture sql)
{
    private const string DefaultPassword = "a long passphrase for tests";
    private const string NewPassword = "a brand new passphrase for tests";
    private const string VerificationSubject = "Verify your HireFlow email";
    private const string ResetSubject = "Reset your HireFlow password";
    private const string VerificationPrefix = "Verification token: ";
    private const string ResetPrefix = "Password reset token: ";
    private const string SameOrigin = "http://localhost";

    [Fact]
    public async Task Login_stores_only_hashes_and_sets_secure_scoped_cookies()
    {
        using var client = CreateCookieClient();
        var email = UniqueEmail();
        await RegisterVerifiedAsync(client, email);

        using var login = await LoginAsync(client, email, DefaultPassword);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var session = SessionCookies.From(login);

        Assert.True(session.SetCookieHeaders.TryGetValue("hf_refresh", out var refreshHeader));
        Assert.True(session.SetCookieHeaders.TryGetValue("hf_csrf", out var csrfHeader));
        AssertCookieAttributes(refreshHeader!, httpOnly: true);
        AssertCookieAttributes(csrfHeader!, httpOnly: false);
        Assert.False(string.IsNullOrWhiteSpace(session.Refresh));
        Assert.False(string.IsNullOrWhiteSpace(session.Csrf));
        Assert.NotEqual(session.Refresh, session.Csrf);

        using var body = await ReadJsonAsync(login);
        var rawBody = await login.Content.ReadAsStringAsync();
        Assert.False(rawBody.Contains(session.Refresh, StringComparison.Ordinal));
        Assert.False(rawBody.Contains(session.Csrf, StringComparison.Ordinal));
        var accessToken = body.RootElement.GetProperty("accessToken").GetString()!;
        var payload = DecodeJwtPayload(accessToken);
        var sessionId = payload.GetProperty("sid").GetGuid();

        using var scope = sql.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
        var stored = await database.RefreshTokens.AsNoTracking().SingleAsync(token => token.FamilyId == sessionId);
        Assert.Equal(32, stored.TokenHash.Length);
        Assert.Equal(32, stored.CsrfTokenHash.Length);
        Assert.Equal(SHA256.HashData(Encoding.UTF8.GetBytes(session.Refresh)), stored.TokenHash);
        Assert.Equal(SHA256.HashData(Encoding.UTF8.GetBytes(session.Csrf)), stored.CsrfTokenHash);
        Assert.NotEqual(Encoding.UTF8.GetBytes(session.Refresh), stored.TokenHash);
        Assert.True(stored.ExpiresAtUtc > DateTime.UtcNow.AddDays(6));
        Assert.Null(stored.RevokedAtUtc);
    }

    [Fact]
    public async Task Refresh_rotates_tokens_and_replaying_old_token_revokes_family()
    {
        using var client = CreateCookieClient();
        var email = UniqueEmail();
        await RegisterVerifiedAsync(client, email);
        using var login = await LoginAsync(client, email, DefaultPassword);
        var initial = SessionCookies.From(login);
        using var loginBody = await ReadJsonAsync(login);
        var initialAccess = loginBody.RootElement.GetProperty("accessToken").GetString()!;
        var familyId = DecodeJwtPayload(initialAccess).GetProperty("sid").GetGuid();

        using var refreshed = await RefreshAsync(client, initial);
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        var rotated = SessionCookies.From(refreshed);
        Assert.NotEqual(initial.Refresh, rotated.Refresh);
        Assert.NotEqual(initial.Csrf, rotated.Csrf);
        Assert.True(rotated.SetCookieHeaders.TryGetValue("hf_refresh", out var refreshHeader));
        AssertCookieAttributes(refreshHeader!, httpOnly: true);
        using var refreshBody = await ReadJsonAsync(refreshed);
        Assert.Equal(600, refreshBody.RootElement.GetProperty("expiresIn").GetInt32());
        var rotatedAccess = refreshBody.RootElement.GetProperty("accessToken").GetString()!;
        Assert.Equal(familyId, DecodeJwtPayload(rotatedAccess).GetProperty("sid").GetGuid());

        using (var scope = sql.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            var rows = await database.RefreshTokens.AsNoTracking()
                .Where(token => token.FamilyId == familyId)
                .OrderBy(token => token.CreatedAtUtc)
                .ToListAsync();
            Assert.Equal(2, rows.Count);
            Assert.NotNull(rows[0].RevokedAtUtc);
            Assert.Equal(rows[1].TokenId, rows[0].ReplacedByTokenId);
            Assert.Null(rows[1].RevokedAtUtc);
            Assert.Equal(familyId, rows[1].FamilyId);
        }

        using (var protectedCall = await ChangePasswordAsync(client, rotatedAccess, "wrong current password", NewPassword))
        {
            Assert.Equal(HttpStatusCode.BadRequest, protectedCall.StatusCode);
            await AssertProblemCodeAsync(protectedCall, "INVALID_CURRENT_PASSWORD");
        }

        // Replaying the rotated-out token revokes the whole family, including the newest token.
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
            Assert.All(rows, row => Assert.NotNull(row.RevokedAtUtc));
        }

        using (var revokedAccessCall = await ChangePasswordAsync(client, rotatedAccess, "wrong current password", NewPassword))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, revokedAccessCall.StatusCode);
            await AssertProblemCodeAsync(revokedAccessCall, "UNAUTHENTICATED");
        }

        using (var newestRefresh = await RefreshAsync(client, rotated))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, newestRefresh.StatusCode);
            await AssertProblemCodeAsync(newestRefresh, "INVALID_REFRESH_TOKEN");
        }
    }

    [Fact]
    public async Task Logout_revokes_family_clears_cookies_and_invalidates_access_token()
    {
        using var client = CreateCookieClient();
        var email = UniqueEmail();
        await RegisterVerifiedAsync(client, email);
        using var login = await LoginAsync(client, email, DefaultPassword);
        var session = SessionCookies.From(login);
        using var body = await ReadJsonAsync(login);
        var accessToken = body.RootElement.GetProperty("accessToken").GetString()!;
        var familyId = DecodeJwtPayload(accessToken).GetProperty("sid").GetGuid();

        using var logout = await LogoutAsync(client, session);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        var cleared = SessionCookies.From(logout);
        Assert.True(cleared.SetCookieHeaders.TryGetValue("hf_refresh", out var clearedRefresh));
        Assert.True(cleared.SetCookieHeaders.TryGetValue("hf_csrf", out var clearedCsrf));
        Assert.Contains("expires=", clearedRefresh, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("expires=", clearedCsrf, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(string.Empty, cleared.Refresh);
        Assert.Equal(string.Empty, cleared.Csrf);

        using (var scope = sql.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            var rows = await database.RefreshTokens.AsNoTracking()
                .Where(token => token.FamilyId == familyId)
                .ToListAsync();
            Assert.NotEmpty(rows);
            Assert.All(rows, row => Assert.NotNull(row.RevokedAtUtc));
        }

        using (var protectedCall = await ChangePasswordAsync(client, accessToken, "wrong current password", NewPassword))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, protectedCall.StatusCode);
            await AssertProblemCodeAsync(protectedCall, "UNAUTHENTICATED");
        }

        using (var refreshAfterLogout = await RefreshAsync(client, session))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, refreshAfterLogout.StatusCode);
            await AssertProblemCodeAsync(refreshAfterLogout, "INVALID_REFRESH_TOKEN");
        }
    }

    [Fact]
    public async Task Refresh_and_logout_require_allowed_origin_and_matching_csrf()
    {
        using var client = CreateCookieClient();
        var email = UniqueEmail();
        await RegisterVerifiedAsync(client, email);
        using var login = await LoginAsync(client, email, DefaultPassword);
        var session = SessionCookies.From(login);

        using (var noOrigin = await RefreshAsync(client, session, origin: null))
        {
            Assert.Equal(HttpStatusCode.Forbidden, noOrigin.StatusCode);
            await AssertProblemCodeAsync(noOrigin, "CSRF_ORIGIN_INVALID");
        }

        using (var evilOrigin = await RefreshAsync(client, session, origin: "https://evil.example"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, evilOrigin.StatusCode);
            await AssertProblemCodeAsync(evilOrigin, "CSRF_ORIGIN_INVALID");
        }

        using (var noCsrfHeader = await RefreshAsync(client, session, csrfHeader: null, includeCsrfHeader: false))
        {
            Assert.Equal(HttpStatusCode.Forbidden, noCsrfHeader.StatusCode);
            await AssertProblemCodeAsync(noCsrfHeader, "CSRF_INVALID");
        }

        using (var wrongCsrfHeader = await RefreshAsync(client, session, csrfHeader: "not-the-csrf-token"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, wrongCsrfHeader.StatusCode);
            await AssertProblemCodeAsync(wrongCsrfHeader, "CSRF_INVALID");
        }

        using (var mismatchedCsrfPair = await RefreshAsync(client, session, csrfHeader: "still-not-the-csrf-token"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, mismatchedCsrfPair.StatusCode);
            await AssertProblemCodeAsync(mismatchedCsrfPair, "CSRF_INVALID");
        }

        // Rejected CSRF/Origin attempts must not revoke the legitimate session.
        using var refreshed = await RefreshAsync(client, session);
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        var rotated = SessionCookies.From(refreshed);

        using (var evilLogout = await LogoutAsync(client, rotated, origin: "https://evil.example"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, evilLogout.StatusCode);
            await AssertProblemCodeAsync(evilLogout, "CSRF_ORIGIN_INVALID");
        }

        using (var logoutWithoutCsrf = await LogoutAsync(client, rotated, includeCsrfHeader: false))
        {
            Assert.Equal(HttpStatusCode.Forbidden, logoutWithoutCsrf.StatusCode);
            await AssertProblemCodeAsync(logoutWithoutCsrf, "CSRF_INVALID");
        }

        using var stillValid = await RefreshAsync(client, rotated);
        Assert.Equal(HttpStatusCode.OK, stillValid.StatusCode);
        var latest = SessionCookies.From(stillValid);
        using var logout = await LogoutAsync(client, latest);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
    }

    [Fact]
    public async Task Disabled_user_and_expired_refresh_session_are_denied_on_refresh_and_protected_requests()
    {
        using var client = CreateCookieClient();
        var email = UniqueEmail();
        var userId = await RegisterVerifiedAsync(client, email);
        using var login = await LoginAsync(client, email, DefaultPassword);
        var session = SessionCookies.From(login);
        using var body = await ReadJsonAsync(login);
        var accessToken = body.RootElement.GetProperty("accessToken").GetString()!;
        var familyId = DecodeJwtPayload(accessToken).GetProperty("sid").GetGuid();

        using (var scope = sql.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            var user = await database.Users.SingleAsync(candidate => candidate.Id == userId);
            user.IsActive = false;
            await database.SaveChangesAsync();
        }

        using (var refreshDisabled = await RefreshAsync(client, session))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, refreshDisabled.StatusCode);
            await AssertProblemCodeAsync(refreshDisabled, "INVALID_REFRESH_TOKEN");
        }

        using (var scope = sql.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            var rows = await database.RefreshTokens.AsNoTracking()
                .Where(token => token.FamilyId == familyId)
                .ToListAsync();
            Assert.All(rows, row => Assert.NotNull(row.RevokedAtUtc));
        }

        using (var protectedCall = await ChangePasswordAsync(client, accessToken, DefaultPassword, NewPassword))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, protectedCall.StatusCode);
            await AssertProblemCodeAsync(protectedCall, "UNAUTHENTICATED");
        }

        var secondEmail = UniqueEmail();
        var secondUserId = await RegisterVerifiedAsync(client, secondEmail);
        using var secondLogin = await LoginAsync(client, secondEmail, DefaultPassword);
        var secondSession = SessionCookies.From(secondLogin);
        using var secondBody = await ReadJsonAsync(secondLogin);
        var secondAccess = secondBody.RootElement.GetProperty("accessToken").GetString()!;
        var secondFamilyId = DecodeJwtPayload(secondAccess).GetProperty("sid").GetGuid();

        using (var scope = sql.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            var rows = await database.RefreshTokens.Where(token => token.FamilyId == secondFamilyId).ToListAsync();
            foreach (var row in rows)
            {
                row.ExpiresAtUtc = DateTime.UtcNow.AddMinutes(-1);
            }

            await database.SaveChangesAsync();
        }

        using (var expiredRefresh = await RefreshAsync(client, secondSession))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, expiredRefresh.StatusCode);
            await AssertProblemCodeAsync(expiredRefresh, "INVALID_REFRESH_TOKEN");
        }

        using (var expiredSessionCall = await ChangePasswordAsync(client, secondAccess, DefaultPassword, NewPassword))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, expiredSessionCall.StatusCode);
            await AssertProblemCodeAsync(expiredSessionCall, "UNAUTHENTICATED");
        }

        Assert.NotEqual(Guid.Empty, secondUserId);
    }

    [Fact]
    public async Task Password_change_and_password_reset_revoke_existing_refresh_families()
    {
        using var client = CreateCookieClient();
        var email = UniqueEmail();
        var userId = await RegisterVerifiedAsync(client, email);
        using var firstLogin = await LoginAsync(client, email, DefaultPassword);
        var firstSession = SessionCookies.From(firstLogin);
        using var firstBody = await ReadJsonAsync(firstLogin);
        var firstAccess = firstBody.RootElement.GetProperty("accessToken").GetString()!;

        using (var changed = await ChangePasswordAsync(client, firstAccess, DefaultPassword, NewPassword))
        {
            Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
        }

        using (var refreshAfterChange = await RefreshAsync(client, firstSession))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, refreshAfterChange.StatusCode);
            await AssertProblemCodeAsync(refreshAfterChange, "INVALID_REFRESH_TOKEN");
        }

        using var secondLogin = await LoginAsync(client, email, NewPassword);
        var secondSession = SessionCookies.From(secondLogin);

        using (var forgot = await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new { email }))
        {
            Assert.Equal(HttpStatusCode.Accepted, forgot.StatusCode);
        }

        var resetToken = ReadTokenFromPickup(sql.Factory.StorageRoot, email, ResetSubject, ResetPrefix);
        using (var reset = await client.PostAsJsonAsync("/api/v1/auth/reset-password",
            new { userId, token = resetToken, newPassword = DefaultPassword }))
        {
            Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        }

        using (var refreshAfterReset = await RefreshAsync(client, secondSession))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, refreshAfterReset.StatusCode);
            await AssertProblemCodeAsync(refreshAfterReset, "INVALID_REFRESH_TOKEN");
        }
    }

    private HttpClient CreateCookieClient() =>
        sql.Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = false,
            AllowAutoRedirect = false,
        });

    private static string UniqueEmail() => $"session-{Guid.NewGuid():N}@example.test";

    private async Task<Guid> RegisterVerifiedAsync(HttpClient client, string email)
    {
        using (var registration = await client.PostAsJsonAsync("/api/v1/auth/register",
            new { email, password = DefaultPassword, fullName = "Test Candidate" }))
        {
            Assert.Equal(HttpStatusCode.Created, registration.StatusCode);
            using var body = await ReadJsonAsync(registration);
            var userId = body.RootElement.GetProperty("userId").GetGuid();
            var token = ReadTokenFromPickup(sql.Factory.StorageRoot, email, VerificationSubject, VerificationPrefix);
            using var verified = await client.PostAsJsonAsync("/api/v1/auth/verify-email", new { userId, token });
            Assert.Equal(HttpStatusCode.NoContent, verified.StatusCode);
            return userId;
        }
    }

    private static Task<HttpResponseMessage> LoginAsync(HttpClient client, string email, string password) =>
        client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });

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

    private static Task<HttpResponseMessage> ChangePasswordAsync(
        HttpClient client, string accessToken, string currentPassword, string newPassword)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/change-password")
        {
            Content = JsonContent.Create(new { currentPassword, newPassword }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client.SendAsync(request);
    }

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync());

    private static async Task AssertProblemCodeAsync(HttpResponseMessage response, string expectedCode)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var body = await ReadJsonAsync(response);
        Assert.Equal(expectedCode, body.RootElement.GetProperty("code").GetString());
        Assert.Equal((int)response.StatusCode, body.RootElement.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(body.RootElement.GetProperty("traceId").GetString()));
    }

    private static void AssertCookieAttributes(string header, bool httpOnly)
    {
        if (httpOnly)
        {
            Assert.Contains("httponly", header, StringComparison.OrdinalIgnoreCase);
        }
        else
        {
            Assert.DoesNotContain("httponly", header, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Contains("secure", header, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", header, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/api/v1/auth", header, StringComparison.OrdinalIgnoreCase);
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
}
