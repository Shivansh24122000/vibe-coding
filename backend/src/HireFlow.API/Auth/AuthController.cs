using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text;
using HireFlow.Application.Auth;
using HireFlow.Application.Authorization;
using HireFlow.Application.Common.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using MimeKit;

namespace HireFlow.API.Auth;

[ApiController]
[Route("api/v1/auth")]
[RequestSizeLimit(8192)]
public sealed class AuthController(
    IAccountService accounts,
    IAuthSessionService sessions,
    JwtTokenIssuer tokens,
    AuthCookieService cookies) : ControllerBase
{
    [AllowAnonymous]
    [EnableRateLimiting(AuthRateLimitPolicies.Auth)]
    [HttpPost("register")]
    public async Task<IActionResult> Register(RegisterCandidateRequest request, CancellationToken cancellationToken)
    {
        var email = NormalizeEmail(request.Email);
        var userId = await accounts.RegisterCandidateAsync(
            email, request.Password, request.FullName.Trim(), cancellationToken);
        return Created($"/api/v1/users/{userId}", new { userId });
    }

    [AllowAnonymous]
    [EnableRateLimiting(AuthRateLimitPolicies.Auth)]
    [HttpPost("verify-email")]
    public async Task<IActionResult> VerifyEmail(VerifyEmailRequest request, CancellationToken cancellationToken)
    {
        var token = DecodeToken(request.Token, "INVALID_EMAIL_VERIFICATION", "The email verification request is invalid.");
        await accounts.VerifyEmailAsync(request.UserId, token, cancellationToken);
        return NoContent();
    }

    [AllowAnonymous]
    [EnableRateLimiting(AuthRateLimitPolicies.Auth)]
    [HttpPost("login")]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken cancellationToken)
    {
        var account = await accounts.AuthenticateAsync(request.Email.Trim(), request.Password, cancellationToken);
        var session = await sessions.CreateSessionAsync(account, cancellationToken);
        var token = tokens.Issue(account, session.FamilyId);
        cookies.SetSessionCookies(Response, session);
        return Ok(new
        {
            accessToken = token.AccessToken,
            expiresIn = token.ExpiresIn,
            user = new
            {
                userId = account.UserId,
                displayName = account.DisplayName,
                roles = account.Roles,
            },
        });
    }

    [AllowAnonymous]
    [EnableRateLimiting(AuthRateLimitPolicies.Auth)]
    [HttpPost("refresh")]
    public async Task<IActionResult> Refresh(CancellationToken cancellationToken)
    {
        cookies.ValidateOrigin(Request);
        var csrf = cookies.ValidateCsrfPair(Request);
        var refreshToken = cookies.RefreshCookie(Request);
        if (refreshToken is null)
        {
            throw new UnauthorizedAppException(
                "The refresh session is invalid or has expired.", "INVALID_REFRESH_TOKEN");
        }

        RotatedSession rotated;
        try
        {
            rotated = await sessions.RotateAsync(refreshToken, csrf, cancellationToken);
        }
        catch (AppException exception) when (exception.StatusCode == StatusCodes.Status401Unauthorized)
        {
            cookies.ClearSessionCookies(Response);
            throw;
        }

        var token = tokens.Issue(rotated.Account, rotated.FamilyId);
        cookies.SetSessionCookies(Response, rotated);
        return Ok(new
        {
            accessToken = token.AccessToken,
            expiresIn = token.ExpiresIn,
        });
    }

    [AllowAnonymous]
    [EnableRateLimiting(AuthRateLimitPolicies.Auth)]
    [HttpPost("logout")]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        cookies.ValidateOrigin(Request);
        var csrf = cookies.ValidateCsrfPair(Request);
        await sessions.RevokeAsync(cookies.RefreshCookie(Request), csrf, cancellationToken);
        cookies.ClearSessionCookies(Response);
        return NoContent();
    }

    [AllowAnonymous]
    [EnableRateLimiting(AuthRateLimitPolicies.PasswordReset)]
    [HttpPost("forgot-password")]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordRequest request, CancellationToken cancellationToken)
    {
        var email = NormalizeEmail(request.Email);
        await accounts.RequestPasswordResetAsync(email, cancellationToken);
        return StatusCode(StatusCodes.Status202Accepted);
    }

    [AllowAnonymous]
    [EnableRateLimiting(AuthRateLimitPolicies.PasswordReset)]
    [HttpPost("reset-password")]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest request, CancellationToken cancellationToken)
    {
        var token = DecodeToken(request.Token, "INVALID_PASSWORD_RESET", "The password reset request is invalid or has expired.");
        await accounts.ResetPasswordAsync(request.UserId, token, request.NewPassword, cancellationToken);
        cookies.ClearSessionCookies(Response);
        return NoContent();
    }

    [Authorize]
    [HttpGet("me")]
    public async Task<IActionResult> Me(CancellationToken cancellationToken)
    {
        var userId = ResolveUserId();
        var account = await accounts.GetActiveAccountAsync(userId, cancellationToken)
            ?? throw new UnauthorizedAppException("The account is not available.", "ACCOUNT_UNAVAILABLE");
        var candidateOnly = account.Roles.Count > 0
            && account.Roles.All(role => string.Equals(role, AppRoles.Candidate, StringComparison.Ordinal));
        return Ok(new
        {
            userId = account.UserId,
            displayName = account.DisplayName,
            roles = account.Roles,
            permissions = account.Permissions,
            scope = new { candidateOnly, account.DepartmentId },
        });
    }

    [Authorize]
    [EnableRateLimiting(AuthRateLimitPolicies.Auth)]
    [HttpPost("change-password")]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request, CancellationToken cancellationToken)
    {
        var userId = ResolveUserId();
        await accounts.ChangePasswordAsync(userId, request.CurrentPassword, request.NewPassword, cancellationToken);
        cookies.ClearSessionCookies(Response);
        return NoContent();
    }

    private Guid ResolveUserId()
    {
        var value = User.FindFirst(AuthClaims.UserId)?.Value;
        if (!Guid.TryParse(value, out var userId))
        {
            throw new UnauthorizedAppException();
        }

        return userId;
    }

    private static string NormalizeEmail(string email)
    {
        var trimmed = email.Trim();
        if (!MailboxAddress.TryParse(trimmed, out var mailbox)
            || !string.Equals(mailbox.Address, trimmed, StringComparison.Ordinal))
        {
            throw new ValidationAppException(errors: new Dictionary<string, string[]> { ["email"] = ["Enter a valid email address."] });
        }

        return trimmed;
    }

    private static string DecodeToken(string encodedToken, string code, string detail)
    {
        try
        {
            return Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(encodedToken));
        }
        catch (FormatException)
        {
            throw new ValidationAppException(detail, code: code);
        }
    }
}

public sealed record RegisterCandidateRequest(
    [Required, EmailAddress, StringLength(254)] string Email,
    [Required, StringLength(128, MinimumLength = 15)] string Password,
    [Required, StringLength(150)] string FullName);

public sealed record LoginRequest(
    [Required, EmailAddress, StringLength(254)] string Email,
    [Required, StringLength(128)] string Password);

public sealed record VerifyEmailRequest(
    Guid UserId,
    [Required, StringLength(2048)] string Token);

public sealed record ForgotPasswordRequest(
    [Required, EmailAddress, StringLength(254)] string Email);

public sealed record ResetPasswordRequest(
    Guid UserId,
    [Required, StringLength(2048)] string Token,
    [Required, StringLength(128, MinimumLength = 15)] string NewPassword);

public sealed record ChangePasswordRequest(
    [Required, StringLength(128)] string CurrentPassword,
    [Required, StringLength(128, MinimumLength = 15)] string NewPassword);
