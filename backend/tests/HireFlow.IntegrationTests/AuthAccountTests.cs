using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using HireFlow.Infrastructure.Identity;
using HireFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;

namespace HireFlow.IntegrationTests;

[Collection(SqlServerCollection.Name)]
public sealed class AuthAccountTests(SqlServerFixture sql)
{
    private const string DefaultPassword = "a long passphrase for tests";
    private const string NewPassword = "a brand new passphrase for tests";
    private const string VerificationSubject = "Verify your HireFlow email";
    private const string ResetSubject = "Reset your HireFlow password";
    private const string VerificationPrefix = "Verification token: ";
    private const string ResetPrefix = "Password reset token: ";

    [Fact]
    public async Task Unverified_candidate_cannot_sign_in_and_verified_candidate_can_change_password()
    {
        using var client = sql.Factory.CreateClient();
        var email = UniqueEmail();
        var userId = await RegisterAsync(client, email, verify: false);

        using (var unverifiedLogin = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { email, password = DefaultPassword }))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, unverifiedLogin.StatusCode);
            await AssertProblemCodeAsync(unverifiedLogin, "INVALID_CREDENTIALS");
        }

        await VerifyAsync(client, userId, email);

        using var login = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { email, password = DefaultPassword });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        using var loginBody = await ReadJsonAsync(login);
        var accessToken = loginBody.RootElement.GetProperty("accessToken").GetString();
        Assert.False(string.IsNullOrWhiteSpace(accessToken));
        Assert.Equal(600, loginBody.RootElement.GetProperty("expiresIn").GetInt32());
        var loginUser = loginBody.RootElement.GetProperty("user");
        Assert.Equal(userId, loginUser.GetProperty("userId").GetGuid());
        Assert.Equal("Test Candidate", loginUser.GetProperty("displayName").GetString());
        Assert.Equal(["Candidate"], loginUser.GetProperty("roles").EnumerateArray().Select(role => role.GetString() ?? string.Empty).ToArray());
        Assert.False(loginBody.RootElement.TryGetProperty("token", out _));

        var payload = DecodeJwtPayload(accessToken!);
        Assert.Equal(userId.ToString(), payload.GetProperty("sub").GetString());
        Assert.Equal("HireFlow.Tests", payload.GetProperty("iss").GetString());
        Assert.Equal("HireFlow.Tests", payload.GetProperty("aud").GetString());
        Assert.Equal(600, payload.GetProperty("exp").GetInt64() - payload.GetProperty("nbf").GetInt64());
        Assert.Equal("Candidate", payload.GetProperty("role").GetString());

        using var noToken = await client.PostAsJsonAsync("/api/v1/auth/change-password",
            new { currentPassword = DefaultPassword, newPassword = NewPassword });
        Assert.Equal(HttpStatusCode.Unauthorized, noToken.StatusCode);

        using var wrongCurrent = await ChangePasswordAsync(client, accessToken!, "not the current password", NewPassword);
        Assert.Equal(HttpStatusCode.BadRequest, wrongCurrent.StatusCode);
        await AssertProblemCodeAsync(wrongCurrent, "INVALID_CURRENT_PASSWORD");

        using var shortNew = await ChangePasswordAsync(client, accessToken!, DefaultPassword, "too short");
        Assert.Equal(HttpStatusCode.BadRequest, shortNew.StatusCode);
        await AssertProblemCodeAsync(shortNew, "VALIDATION_FAILED");

        using var changed = await ChangePasswordAsync(client, accessToken!, DefaultPassword, NewPassword);
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);

        using var oldToken = await ChangePasswordAsync(client, accessToken!, NewPassword, "another long passphrase for tests");
        Assert.Equal(HttpStatusCode.Unauthorized, oldToken.StatusCode);
        await AssertProblemCodeAsync(oldToken, "UNAUTHENTICATED");

        using var oldPasswordLogin = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { email, password = DefaultPassword });
        Assert.Equal(HttpStatusCode.Unauthorized, oldPasswordLogin.StatusCode);

        using var newPasswordLogin = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { email, password = NewPassword });
        Assert.Equal(HttpStatusCode.OK, newPasswordLogin.StatusCode);
    }

    [Fact]
    public async Task Disabled_account_is_denied_for_login_existing_access_token_and_password_reset()
    {
        using var client = sql.Factory.CreateClient();
        var email = UniqueEmail();
        var userId = await RegisterVerifiedAsync(client, email);
        var accessToken = await LoginAsync(client, email, DefaultPassword);

        using (var forgot = await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new { email }))
        {
            Assert.Equal(HttpStatusCode.Accepted, forgot.StatusCode);
        }

        var resetToken = ReadTokenFromPickup(sql.Factory.StorageRoot, email, ResetSubject, ResetPrefix);

        using (var scope = sql.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            var user = await database.Users.SingleAsync(candidate => candidate.Id == userId);
            user.IsActive = false;
            await database.SaveChangesAsync();
        }

        using (var login = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { email, password = DefaultPassword }))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
            await AssertProblemCodeAsync(login, "INVALID_CREDENTIALS");
        }

        using (var protectedCall = await ChangePasswordAsync(client, accessToken, DefaultPassword, NewPassword))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, protectedCall.StatusCode);
            await AssertProblemCodeAsync(protectedCall, "UNAUTHENTICATED");
        }

        using (var reset = await client.PostAsJsonAsync("/api/v1/auth/reset-password",
            new { userId, token = resetToken, newPassword = NewPassword }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, reset.StatusCode);
            await AssertProblemCodeAsync(reset, "INVALID_PASSWORD_RESET");
        }

        var resetFilesBefore = ResetEmailCount(email);
        using (var forgot = await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new { email }))
        {
            Assert.Equal(HttpStatusCode.Accepted, forgot.StatusCode);
        }

        Assert.Equal(resetFilesBefore, ResetEmailCount(email));

        using (var resetCurrent = await client.PostAsJsonAsync("/api/v1/auth/reset-password",
            new { userId, token = resetToken, newPassword = DefaultPassword }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, resetCurrent.StatusCode);
        }
    }

    [Fact]
    public async Task Repeated_wrong_passwords_lock_the_account_and_unknown_email_is_generic()
    {
        using var client = sql.Factory.CreateClient();
        var email = UniqueEmail();
        var userId = await RegisterVerifiedAsync(client, email);

        using (var unknown = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { email = UniqueEmail(), password = DefaultPassword }))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
            var unknownDetail = (await AssertProblemCodeAsync(unknown, "INVALID_CREDENTIALS"));
            Assert.False(string.IsNullOrWhiteSpace(unknownDetail));
        }

        for (var attempt = 1; attempt <= 4; attempt++)
        {
            using var wrong = await client.PostAsJsonAsync("/api/v1/auth/login",
                new { email, password = $"wrong passphrase attempt {attempt} value" });
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
            await AssertProblemCodeAsync(wrong, "INVALID_CREDENTIALS");
        }

        using (var locked = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { email, password = "wrong passphrase attempt 5 value" }))
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, locked.StatusCode);
            await AssertProblemCodeAsync(locked, "ACCOUNT_LOCKED");
        }

        using (var correctWhileLocked = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { email, password = DefaultPassword }))
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, correctWhileLocked.StatusCode);
            await AssertProblemCodeAsync(correctWhileLocked, "ACCOUNT_LOCKED");
        }

        using (var scope = sql.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            var user = await database.Users.SingleAsync(candidate => candidate.Id == userId);
            Assert.NotNull(user.LockoutEnd);
            Assert.True(user.LockoutEnd > DateTimeOffset.UtcNow,
                $"Expected an active lockout; count={user.AccessFailedCount}, lockoutEnd={user.LockoutEnd:O}.");
        }

        // A successful password reset unlocks the account and lets the new password sign in.
        using (var forgot = await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new { email }))
        {
            Assert.Equal(HttpStatusCode.Accepted, forgot.StatusCode);
        }

        var resetToken = ReadTokenFromPickup(sql.Factory.StorageRoot, email, ResetSubject, ResetPrefix);
        using (var reset = await client.PostAsJsonAsync("/api/v1/auth/reset-password",
            new { userId, token = resetToken, newPassword = NewPassword }))
        {
            Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        }

        using (var login = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { email, password = NewPassword }))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }
    }

    [Fact]
    public async Task Forgot_password_returns_generic_accepted_and_reset_is_single_use()
    {
        using var client = sql.Factory.CreateClient();
        var unknownEmail = UniqueEmail();

        using (var unknown = await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new { email = unknownEmail }))
        {
            Assert.Equal(HttpStatusCode.Accepted, unknown.StatusCode);
            Assert.Equal(string.Empty, await unknown.Content.ReadAsStringAsync());
        }

        Assert.Equal(0, ResetEmailCount(unknownEmail));

        var unverifiedEmail = UniqueEmail();
        await RegisterAsync(client, unverifiedEmail, verify: false);
        using (var unverified = await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new { email = unverifiedEmail }))
        {
            Assert.Equal(HttpStatusCode.Accepted, unverified.StatusCode);
        }

        Assert.Equal(0, ResetEmailCount(unverifiedEmail));

        var email = UniqueEmail();
        var userId = await RegisterVerifiedAsync(client, email);
        var oldAccessToken = await LoginAsync(client, email, DefaultPassword);
        using (var forgot = await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new { email }))
        {
            Assert.Equal(HttpStatusCode.Accepted, forgot.StatusCode);
            Assert.Equal(string.Empty, await forgot.Content.ReadAsStringAsync());
        }

        var resetToken = ReadTokenFromPickup(sql.Factory.StorageRoot, email, ResetSubject, ResetPrefix);

        using (var malformed = await client.PostAsJsonAsync("/api/v1/auth/reset-password",
            new { userId, token = "not-base64url", newPassword = NewPassword }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
            await AssertProblemCodeAsync(malformed, "INVALID_PASSWORD_RESET");
        }

        using (var wrongUser = await client.PostAsJsonAsync("/api/v1/auth/reset-password",
            new { userId = Guid.NewGuid(), token = resetToken, newPassword = NewPassword }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, wrongUser.StatusCode);
            await AssertProblemCodeAsync(wrongUser, "INVALID_PASSWORD_RESET");
        }

        using (var shortPassword = await client.PostAsJsonAsync("/api/v1/auth/reset-password",
            new { userId, token = resetToken, newPassword = "too short" }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, shortPassword.StatusCode);
            await AssertProblemCodeAsync(shortPassword, "VALIDATION_FAILED");
        }

        using (var wrongUserWithValidPassword = await client.PostAsJsonAsync("/api/v1/auth/reset-password",
            new { userId = Guid.NewGuid(), token = resetToken, newPassword = NewPassword }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, wrongUserWithValidPassword.StatusCode);
        }

        using (var reset = await client.PostAsJsonAsync("/api/v1/auth/reset-password",
            new { userId, token = resetToken, newPassword = NewPassword }))
        {
            Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        }

        using (var replay = await client.PostAsJsonAsync("/api/v1/auth/reset-password",
            new { userId, token = resetToken, newPassword = "another long passphrase for tests" }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
            await AssertProblemCodeAsync(replay, "INVALID_PASSWORD_RESET");
        }

        using (var oldTokenAfterReset = await ChangePasswordAsync(client, oldAccessToken, NewPassword, "another long passphrase for tests"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, oldTokenAfterReset.StatusCode);
            await AssertProblemCodeAsync(oldTokenAfterReset, "UNAUTHENTICATED");
        }

        using (var oldPassword = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { email, password = DefaultPassword }))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, oldPassword.StatusCode);
        }

        using (var newPassword = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { email, password = NewPassword }))
        {
            Assert.Equal(HttpStatusCode.OK, newPassword.StatusCode);
        }
    }

    [Fact]
    public async Task Auth_endpoints_are_throttled_per_ip_with_problem_details()
    {
        var overrides = new Dictionary<string, string?>
        {
            ["Auth:RateLimit:PermitLimit"] = "2",
            ["Auth:RateLimit:WindowSeconds"] = "60",
            ["Auth:RateLimit:PasswordResetPermitLimit"] = "2",
            ["Auth:RateLimit:PasswordResetWindowSeconds"] = "60",
        };
        await using var factory = new HireFlowWebApplicationFactory(
            sql.ConnectionString, sql.Factory.StorageRoot, overrides);
        using var client = factory.CreateClient();

        for (var attempt = 1; attempt <= 2; attempt++)
        {
            using var login = await client.PostAsJsonAsync("/api/v1/auth/login",
                new { email = UniqueEmail(), password = DefaultPassword });
            Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
        }

        using (var throttledLogin = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { email = UniqueEmail(), password = DefaultPassword }))
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, throttledLogin.StatusCode);
            await AssertProblemCodeAsync(throttledLogin, "TOO_MANY_REQUESTS");
        }

        for (var attempt = 1; attempt <= 2; attempt++)
        {
            using var forgot = await client.PostAsJsonAsync("/api/v1/auth/forgot-password",
                new { email = UniqueEmail() });
            Assert.Equal(HttpStatusCode.Accepted, forgot.StatusCode);
        }

        using (var throttledForgot = await client.PostAsJsonAsync("/api/v1/auth/forgot-password",
            new { email = UniqueEmail() }))
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, throttledForgot.StatusCode);
            await AssertProblemCodeAsync(throttledForgot, "TOO_MANY_REQUESTS");
        }
    }

    private static string UniqueEmail() => $"auth-{Guid.NewGuid():N}@example.test";

    private async Task<Guid> RegisterVerifiedAsync(HttpClient client, string email)
    {
        var userId = await RegisterAsync(client, email, verify: false);
        await VerifyAsync(client, userId, email);
        return userId;
    }

    private async Task<Guid> RegisterAsync(HttpClient client, string email, bool verify)
    {
        using var registration = await client.PostAsJsonAsync("/api/v1/auth/register",
            new { email, password = DefaultPassword, fullName = "Test Candidate", role = "Admin", roles = new[] { "Admin" } });
        Assert.Equal(HttpStatusCode.Created, registration.StatusCode);
        var payload = await ReadJsonAsync(registration);
        var userId = payload.RootElement.GetProperty("userId").GetGuid();
        if (verify)
        {
            await VerifyAsync(client, userId, email);
        }

        return userId;
    }

    private async Task VerifyAsync(HttpClient client, Guid userId, string email)
    {
        var token = ReadTokenFromPickup(sql.Factory.StorageRoot, email, VerificationSubject, VerificationPrefix);
        using var verified = await client.PostAsJsonAsync("/api/v1/auth/verify-email", new { userId, token });
        Assert.Equal(HttpStatusCode.NoContent, verified.StatusCode);
    }

    private static async Task<string> LoginAsync(HttpClient client, string email, string password)
    {
        using var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        using var body = await ReadJsonAsync(login);
        return body.RootElement.GetProperty("accessToken").GetString()!;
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

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        return JsonDocument.Parse(body);
    }

    private static async Task<string?> AssertProblemCodeAsync(HttpResponseMessage response, string expectedCode)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var body = await ReadJsonAsync(response);
        Assert.Equal(expectedCode, body.RootElement.GetProperty("code").GetString());
        Assert.Equal((int)response.StatusCode, body.RootElement.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(body.RootElement.GetProperty("traceId").GetString()));
        return body.RootElement.TryGetProperty("detail", out var detail) ? detail.GetString() : null;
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
}
