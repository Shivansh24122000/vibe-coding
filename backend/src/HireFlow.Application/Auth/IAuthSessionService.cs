namespace HireFlow.Application.Auth;

/// <summary>
/// Session/refresh-token port. Refresh tokens are opaque random values; implementations persist
/// only their hashes with a family id, rotation link and expiry metadata. Rotation is atomic and
/// presenting an already-rotated/revoked token revokes the whole family.
/// </summary>
public interface IAuthSessionService
{
    Task<IssuedSession> CreateSessionAsync(AuthenticatedAccount account, CancellationToken cancellationToken = default);

    /// <summary>
    /// Rotates a refresh token. Invalid, expired, revoked/reused or deactivated-user sessions are
    /// rejected with an application exception; reuse revokes the whole token family.
    /// </summary>
    Task<RotatedSession> RotateAsync(
        string refreshToken, string csrfToken, CancellationToken cancellationToken = default);

    /// <summary>Revokes the family owning the supplied refresh token. Missing tokens are ignored.</summary>
    Task RevokeAsync(string? refreshToken, string csrfToken, CancellationToken cancellationToken = default);

    Task<bool> IsFamilyActiveAsync(Guid userId, Guid familyId, CancellationToken cancellationToken = default);

    Task RevokeAllForUserAsync(Guid userId, CancellationToken cancellationToken = default);
}

public sealed record IssuedSession(
    string RefreshToken,
    string CsrfToken,
    Guid FamilyId,
    DateTime ExpiresAtUtc);

public sealed record RotatedSession(
    AuthenticatedAccount Account,
    string RefreshToken,
    string CsrfToken,
    Guid FamilyId,
    DateTime ExpiresAtUtc);
