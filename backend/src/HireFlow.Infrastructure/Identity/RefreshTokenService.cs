using System.Data;
using System.Security.Cryptography;
using HireFlow.Application.Auth;
using HireFlow.Application.Common.Exceptions;
using HireFlow.Domain.Candidates;
using HireFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HireFlow.Infrastructure.Identity;

public sealed class RefreshTokenService(
    HireFlowDbContext database,
    TimeProvider timeProvider,
    IOptions<RefreshTokenOptions> options) : IAuthSessionService
{
    private const int TokenBytes = 32;
    private readonly int _refreshDays = options.Value.RefreshDays;

    public async Task<IssuedSession> CreateSessionAsync(
        AuthenticatedAccount account, CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var expiresAtUtc = now.AddDays(_refreshDays);
        var refreshToken = GenerateToken();
        var csrfToken = GenerateToken();
        var familyId = Guid.NewGuid();

        database.RefreshTokens.Add(new RefreshToken
        {
            TokenId = Guid.NewGuid(),
            UserId = account.UserId,
            TokenHash = Hash(refreshToken),
            FamilyId = familyId,
            CsrfTokenHash = Hash(csrfToken),
            ExpiresAtUtc = expiresAtUtc,
            CreatedAtUtc = now,
        });
        await database.SaveChangesAsync(cancellationToken);

        return new IssuedSession(refreshToken, csrfToken, familyId, expiresAtUtc);
    }

    public async Task<RotatedSession> RotateAsync(
        string refreshToken, string csrfToken, CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var hash = Hash(refreshToken);

        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var existing = await database.RefreshTokens
            .FromSqlInterpolated(
                $"SELECT * FROM [RefreshTokens] WITH (UPDLOCK, ROWLOCK) WHERE [TokenHash] = CONVERT(binary(32), {hash})")
            .SingleOrDefaultAsync(cancellationToken);

        if (existing is null)
        {
            await transaction.CommitAsync(cancellationToken);
            throw InvalidRefreshToken();
        }

        if (!CryptographicOperations.FixedTimeEquals(Hash(csrfToken), existing.CsrfTokenHash))
        {
            await transaction.CommitAsync(cancellationToken);
            throw new ForbiddenAppException(
                "The request could not be verified. Refresh the page and try again.", "CSRF_INVALID");
        }

        if (existing.RevokedAtUtc is not null || existing.ReplacedByTokenId is not null)
        {
            // Replay of an already-rotated or revoked token: revoke every token in the family.
            await RevokeFamilyAsync(existing.FamilyId, now, cancellationToken);
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            throw InvalidRefreshToken();
        }

        if (existing.ExpiresAtUtc <= now)
        {
            existing.RevokedAtUtc = now;
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            throw InvalidRefreshToken();
        }

        var user = await database.Users
            .AsNoTracking()
            .Where(account => account.Id == existing.UserId)
            .Select(account => new
            {
                account.Id,
                account.Email,
                account.IsActive,
                account.EmailConfirmed,
                account.SecurityStamp,
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (user is not { IsActive: true, EmailConfirmed: true }
            || string.IsNullOrWhiteSpace(user.Email)
            || string.IsNullOrWhiteSpace(user.SecurityStamp))
        {
            await RevokeFamilyAsync(existing.FamilyId, now, cancellationToken);
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            throw InvalidRefreshToken();
        }

        var roles = await (
                from userRole in database.UserRoles
                join role in database.Roles on userRole.RoleId equals role.Id
                where userRole.UserId == user.Id
                select role.Name!)
            .ToArrayAsync(cancellationToken);
        Array.Sort(roles, StringComparer.Ordinal);

        var permissions = await (
                from userRole in database.UserRoles
                join mapping in database.RolePermissions on userRole.RoleId equals mapping.RoleId
                join permission in database.Permissions on mapping.PermissionId equals permission.PermissionId
                where userRole.UserId == user.Id && permission.IsActive
                select permission.Code)
            .Distinct()
            .ToArrayAsync(cancellationToken);
        Array.Sort(permissions, StringComparer.Ordinal);

        var displayName = await database.Set<CandidateProfile>()
            .AsNoTracking()
            .Where(profile => profile.UserId == user.Id)
            .Select(profile => profile.FullName)
            .SingleOrDefaultAsync(cancellationToken)
            ?? user.Email;

        var newRefreshToken = GenerateToken();
        var newCsrfToken = GenerateToken();
        var newTokenId = Guid.NewGuid();
        var newExpiresAtUtc = now.AddDays(_refreshDays);
        var replacement = new RefreshToken
        {
            TokenId = newTokenId,
            UserId = existing.UserId,
            TokenHash = Hash(newRefreshToken),
            FamilyId = existing.FamilyId,
            CsrfTokenHash = Hash(newCsrfToken),
            ExpiresAtUtc = newExpiresAtUtc,
            CreatedAtUtc = now,
        };
        existing.RevokedAtUtc = now;
        existing.ReplacedByTokenId = newTokenId;
        database.RefreshTokens.Add(replacement);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var account = new AuthenticatedAccount(
            user.Id,
            user.Email,
            displayName,
            roles,
            permissions,
            user.SecurityStamp);
        return new RotatedSession(
            account, newRefreshToken, newCsrfToken, existing.FamilyId, newExpiresAtUtc);
    }

    public async Task RevokeAsync(
        string? refreshToken, string csrfToken, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return;
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var hash = Hash(refreshToken);
        var existing = await database.RefreshTokens
            .FromSqlInterpolated(
                $"SELECT * FROM [RefreshTokens] WITH (UPDLOCK, ROWLOCK) WHERE [TokenHash] = CONVERT(binary(32), {hash})")
            .SingleOrDefaultAsync(cancellationToken);

        if (existing is null)
        {
            return;
        }

        if (!CryptographicOperations.FixedTimeEquals(Hash(csrfToken), existing.CsrfTokenHash))
        {
            throw new ForbiddenAppException(
                "The request could not be verified. Refresh the page and try again.", "CSRF_INVALID");
        }

        await RevokeFamilyAsync(existing.FamilyId, now, cancellationToken);
        await database.SaveChangesAsync(CancellationToken.None);
    }

    public Task<bool> IsFamilyActiveAsync(
        Guid userId, Guid familyId, CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        return database.RefreshTokens
            .AsNoTracking()
            .AnyAsync(
                token => token.UserId == userId
                    && token.FamilyId == familyId
                    && token.RevokedAtUtc == null
                    && token.ExpiresAtUtc > now,
                cancellationToken);
    }

    public async Task RevokeAllForUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        await database.RefreshTokens
            .Where(token => token.UserId == userId && token.RevokedAtUtc == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(token => token.RevokedAtUtc, now),
                cancellationToken);
    }

    private async Task RevokeFamilyAsync(Guid familyId, DateTime now, CancellationToken cancellationToken)
    {
        var activeTokens = await database.RefreshTokens
            .Where(token => token.FamilyId == familyId && token.RevokedAtUtc == null)
            .ToListAsync(cancellationToken);
        foreach (var token in activeTokens)
        {
            token.RevokedAtUtc = now;
        }
    }

    private static string GenerateToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(TokenBytes);
        return Base64UrlEncode(bytes);
    }

    private static byte[] Hash(string value)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(value);
        return SHA256.HashData(bytes);
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static UnauthorizedAppException InvalidRefreshToken() =>
        new("The refresh session is invalid or has expired.", "INVALID_REFRESH_TOKEN");
}
