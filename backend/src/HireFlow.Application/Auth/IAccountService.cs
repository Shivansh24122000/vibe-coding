namespace HireFlow.Application.Auth;

/// <summary>
/// Account lifecycle port for candidate self-registration, email verification, sign-in checks
/// and password recovery. Implementations own Identity details; callers only see application
/// exceptions and sanitized account results.
/// </summary>
public interface IAccountService
{
    Task<Guid> RegisterCandidateAsync(
        string email,
        string password,
        string fullName,
        CancellationToken cancellationToken = default);

    Task VerifyEmailAsync(Guid userId, string token, CancellationToken cancellationToken = default);

    /// <summary>
    /// Starts a password reset when the account exists, is active and has a confirmed email.
    /// Never reveals whether the account exists; email delivery failures are logged and swallowed.
    /// </summary>
    Task RequestPasswordResetAsync(string email, CancellationToken cancellationToken = default);

    Task ResetPasswordAsync(
        Guid userId,
        string token,
        string newPassword,
        CancellationToken cancellationToken = default);

    Task ChangePasswordAsync(
        Guid userId,
        string currentPassword,
        string newPassword,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Verifies credentials with lockout enforcement. Returns the sanitized account data needed
    /// to issue an access token; disabled and unverified accounts are denied.
    /// </summary>
    Task<AuthenticatedAccount> AuthenticateAsync(
        string email,
        string password,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the current active, email-confirmed account with its roles, permissions and
    /// skeleton scope facts for /auth/me. Returns null when the account is unavailable.
    /// </summary>
    Task<AuthenticatedAccount?> GetActiveAccountAsync(
        Guid userId,
        CancellationToken cancellationToken = default);
}

public sealed record AuthenticatedAccount(
    Guid UserId,
    string Email,
    string DisplayName,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Permissions,
    string SecurityStamp,
    long? DepartmentId = null);
