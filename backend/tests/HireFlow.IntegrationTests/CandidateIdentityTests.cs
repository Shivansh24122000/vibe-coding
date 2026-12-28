using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HireFlow.Domain.Candidates;
using HireFlow.Infrastructure.Identity;
using HireFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;

namespace HireFlow.IntegrationTests;

[Collection(SqlServerCollection.Name)]
public sealed class CandidateIdentityTests(SqlServerFixture sql)
{
    [Fact]
    public async Task Registration_assigns_only_candidate_and_verifies_with_the_delivered_token()
    {
        using var client = sql.Factory.CreateClient();
        var email = $"candidate-{Guid.NewGuid():N}@example.test";
        const string password = "a long passphrase for tests";
        using var registration = await client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            email, password, fullName = " Test Candidate ", role = "Admin", roles = new[] { "Admin" },
        });
        Assert.Equal(HttpStatusCode.Created, registration.StatusCode);
        var payload = await registration.Content.ReadFromJsonAsync<JsonElement>();
        var userId = payload.GetProperty("userId").GetGuid();
        Assert.False(payload.TryGetProperty("token", out _));

        using (var scope = sql.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<HireFlowUser>>();
            var user = await users.FindByIdAsync(userId.ToString());
            Assert.NotNull(user);
            Assert.True(user.IsActive);
            Assert.True(user.LockoutEnabled);
            Assert.False(await users.IsEmailConfirmedAsync(user));
            Assert.NotEqual(password, user.PasswordHash);
            Assert.True(await users.CheckPasswordAsync(user, password));
            Assert.Equal(["Candidate"], await users.GetRolesAsync(user));

            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            var profile = await database.Set<CandidateProfile>().SingleAsync(candidate => candidate.UserId == userId);
            Assert.Equal("Test Candidate", profile.FullName);
        }

        using var duplicate = await client.PostAsJsonAsync("/api/v1/auth/register",
            new { email = email.ToUpperInvariant(), password, fullName = "Duplicate" });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        var pickup = Path.Combine(sql.Factory.StorageRoot, "email-pickup");
        var messages = Directory.GetFiles(pickup, "*.eml").Select(path => MimeMessage.Load(path)).ToArray();
        try
        {
            var message = Assert.Single(messages, mail => mail.To.Mailboxes.Any(recipient => recipient.Address == email));
            var tokenLine = Assert.Single(message.TextBody!.Split('\n'), line => line.StartsWith("Verification token: "));
            var token = tokenLine["Verification token: ".Length..].Trim();

            using var wrongUser = await client.PostAsJsonAsync("/api/v1/auth/verify-email",
                new { userId = Guid.NewGuid(), token });
            Assert.Equal(HttpStatusCode.BadRequest, wrongUser.StatusCode);

            using var invalid = await client.PostAsJsonAsync("/api/v1/auth/verify-email",
                new { userId, token = "not-the-issued-token" });
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

            using var verified = await client.PostAsJsonAsync("/api/v1/auth/verify-email", new { userId, token });
            Assert.Equal(HttpStatusCode.NoContent, verified.StatusCode);

            using var replay = await client.PostAsJsonAsync("/api/v1/auth/verify-email", new { userId, token });
            Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
        }
        finally
        {
            foreach (var message in messages) { message.Dispose(); }
        }

        using var verificationScope = sql.CreateScope();
        var verifiedUsers = verificationScope.ServiceProvider.GetRequiredService<UserManager<HireFlowUser>>();
        var verifiedUser = await verifiedUsers.FindByIdAsync(userId.ToString());
        Assert.NotNull(verifiedUser);
        Assert.True(await verifiedUsers.IsEmailConfirmedAsync(verifiedUser));
    }

    [Fact]
    public async Task Registration_rejects_short_passwords()
    {
        using var client = sql.Factory.CreateClient();
        using var response = await client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            email = "short-password@example.test", password = "Short12!", fullName = "Test Candidate",
        });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
