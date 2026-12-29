namespace HireFlow.Application.Auth;

/// <summary>
/// Outbound authentication-email port. Tokens are short-lived, purpose-bound and only sent to the
/// address on the account; the local development implementation writes pickup files to private storage.
/// </summary>
public interface IEmailSender
{
    Task SendVerificationAsync(string email, Guid userId, string token, CancellationToken cancellationToken);

    Task SendPasswordResetAsync(string email, Guid userId, string token, CancellationToken cancellationToken);

    Task SendStaffInvitationAsync(string email, Guid userId, string token, CancellationToken cancellationToken);
}
