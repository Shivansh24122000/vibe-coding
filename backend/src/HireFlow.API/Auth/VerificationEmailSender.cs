using System.Text;
using HireFlow.API.Configuration;
using HireFlow.Infrastructure.Storage;
using HireFlow.Application.Auth;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using MimeKit;

namespace HireFlow.API.Auth;

public sealed class VerificationEmailSender(
    IWebHostEnvironment environment,
    IOptions<EmailOptions> email,
    IOptions<StorageOptions> storage, IOptions<PublicBaseUrlOptions> publicUrl) : IEmailSender
{
    public Task SendVerificationAsync(
        string address, Guid userId, string token, CancellationToken cancellationToken)
    {
        var encodedToken = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
        return SendAsync(
            address,
            "Verify your HireFlow email",
            $"""
             Verify your HireFlow candidate account by submitting the values below.
             POST /api/v1/auth/verify-email
             User ID: {userId}
             Verification token: {encodedToken}

             This token expires in 24 hours.
             """,
            cancellationToken);
    }

    public Task SendPasswordResetAsync(
        string address, Guid userId, string token, CancellationToken cancellationToken)
    {
        var encodedToken = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
        return SendAsync(
            address,
            "Reset your HireFlow password",
            $"""
             A password reset was requested for your HireFlow account. Submit the values below.
             POST /api/v1/auth/reset-password
             User ID: {userId}
             Password reset token: {encodedToken}

             This token expires in 24 hours. If you did not request this, you can ignore this email.
             """,
            cancellationToken);
    }

    public Task SendStaffInvitationAsync(
        string address, Guid userId, string token, CancellationToken cancellationToken)
    {
        var encodedToken = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
        return SendAsync(
            address,
            "Set up your HireFlow staff account",
            $"""
             Your HireFlow administrator invited you to set up a staff account.
             User ID: {userId}
             Invitation token: {encodedToken}
             Set up your account: {publicUrl.Value.PublicBaseUrl.TrimEnd('/')}/auth/accept-invitation#userId={userId}&token={encodedToken}

             This invitation expires in 24 hours.

             If you were not expecting this invitation, contact your administrator.
             """,
            cancellationToken);
    }

    private async Task SendAsync(
        string address, string subject, string body, CancellationToken cancellationToken)
    {
        var options = email.Value;
        var isLocal = environment.IsDevelopment() || environment.IsEnvironment("Testing");
        using var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(options.FromAddress ?? (isLocal ? "hireflow@localhost" : options.Username)));
        message.To.Add(MailboxAddress.Parse(address));
        message.Subject = subject;
        message.Body = new TextPart("plain") { Text = body };

        if (isLocal)
        {
            var pickup = Path.Combine(environment.ContentRootPath, storage.Value.Root, "email-pickup");
            Directory.CreateDirectory(pickup);
            var pendingPath = Path.Combine(pickup, $"{Guid.NewGuid():N}.tmp");
            try
            {
                await message.WriteToAsync(pendingPath, cancellationToken);
                File.Move(pendingPath, Path.ChangeExtension(pendingPath, ".eml"));
            }
            finally
            {
                File.Delete(pendingPath);
            }

            return;
        }

        using var smtp = new SmtpClient { Timeout = 10000 };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        await smtp.ConnectAsync(
            options.Host, options.Port,
            options.Port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls,
            timeout.Token);
        await smtp.AuthenticateAsync(options.Username, options.Password, timeout.Token);
        await smtp.SendAsync(FormatOptions.Default, new SmtpSendRequest(message), timeout.Token);
    }
}
