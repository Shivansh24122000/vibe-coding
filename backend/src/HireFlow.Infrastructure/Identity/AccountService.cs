using HireFlow.Application.Auth;
using HireFlow.Application.Authorization;
using HireFlow.Application.Common.Exceptions;
using HireFlow.Domain.Candidates;
using HireFlow.Domain.Organization;
using HireFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HireFlow.Infrastructure.Identity;

public sealed class AccountService(
    HireFlowDbContext database,
    UserManager<HireFlowUser> users,
    IEmailSender emailSender,
    IAuthSessionService sessions,
    ILogger<AccountService> logger) : IAccountService
{
    public const string CandidateRole = "Candidate";

    public async Task<Guid> RegisterCandidateAsync(
        string email, string password, string fullName, CancellationToken cancellationToken = default)
    {
        ValidateFullName(fullName);
        ValidatePasswordLength(password, "password");

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var user = new HireFlowUser { Id = Guid.NewGuid(), UserName = email, Email = email, IsActive = true };
        try
        {
            var created = await users.CreateAsync(user, password);
            if (!created.Succeeded)
            {
                if (created.Errors.Any(error => error.Code is "DuplicateEmail" or "DuplicateUserName"))
                {
                    throw DuplicateAccount();
                }

                throw new ValidationAppException(errors: PasswordOrEmailValidation(created.Errors, "password", "email"));
            }
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            throw DuplicateAccount();
        }

        var assigned = await users.AddToRoleAsync(user, CandidateRole);
        if (!assigned.Succeeded)
        {
            throw new InvalidOperationException("The candidate role could not be assigned.");
        }

        database.Set<CandidateProfile>().Add(new CandidateProfile
        {
            UserId = user.Id,
            FullName = fullName,
            CreatedBy = user.Id,
        });
        await database.SaveChangesAsync(cancellationToken);

        // Roll back the account and role together if the transport rejects the verification message.
        var token = await users.GenerateEmailConfirmationTokenAsync(user);
        await emailSender.SendVerificationAsync(email, user.Id, token, cancellationToken);
        await transaction.CommitAsync(CancellationToken.None);
        return user.Id;
    }

    public async Task VerifyEmailAsync(Guid userId, string token, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is not { IsActive: true, EmailConfirmed: false }
            || !await users.IsInRoleAsync(user, CandidateRole)
            || !(await users.ConfirmEmailAsync(user, token)).Succeeded)
        {
            throw new ValidationAppException(
                "The email verification request is invalid, expired, or already used.",
                code: "INVALID_EMAIL_VERIFICATION");
        }
    }

    public async Task RequestPasswordResetAsync(string email, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var user = await users.FindByEmailAsync(email);
        if (user is not { IsActive: true, EmailConfirmed: true })
        {
            // Generic response: unknown, inactive and unverified accounts receive no email.
            return;
        }

        var token = await users.GeneratePasswordResetTokenAsync(user);
        try
        {
            await emailSender.SendPasswordResetAsync(email, user.Id, token, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Never reveal account existence or transport state through the reset endpoint.
            // The exception message is intentionally omitted because transports may echo addresses.
            logger.LogWarning(
                "Password reset email transport failed for user {UserId} ({ExceptionType}).",
                user.Id,
                exception.GetType().FullName);
        }
    }

    public async Task ResetPasswordAsync(
        Guid userId, string token, string newPassword, CancellationToken cancellationToken = default)
    {
        ValidatePasswordLength(newPassword, "newPassword");
        cancellationToken.ThrowIfCancellationRequested();

        var user = await users.FindByIdAsync(userId.ToString());
        if (user is not { IsActive: true, EmailConfirmed: true })
        {
            throw InvalidPasswordReset();
        }

        var result = await users.ResetPasswordAsync(user, token, newPassword);
        if (!result.Succeeded)
        {
            if (result.Errors.Any(error => error.Code == "InvalidToken"))
            {
                throw InvalidPasswordReset();
            }

            var passwordErrors = PasswordErrors(result.Errors, "newPassword");
            if (passwordErrors.Count > 0)
            {
                throw new ValidationAppException(errors: passwordErrors);
            }

            throw InvalidPasswordReset();
        }

        // A successful reset unlocks the account and invalidates previously issued access tokens
        // through the security stamp update performed by Identity.
        user.AccessFailedCount = 0;
        user.LockoutEnd = null;
        var unlocked = await users.UpdateAsync(user);
        if (!unlocked.Succeeded)
        {
            throw new InvalidOperationException("The account could not be unlocked after a password reset.");
        }

        await sessions.RevokeAllForUserAsync(user.Id, CancellationToken.None);
    }

    public async Task ChangePasswordAsync(
        Guid userId, string currentPassword, string newPassword, CancellationToken cancellationToken = default)
    {
        ValidatePasswordLength(newPassword, "newPassword");
        cancellationToken.ThrowIfCancellationRequested();

        var user = await users.FindByIdAsync(userId.ToString());
        if (user is not { IsActive: true, EmailConfirmed: true })
        {
            throw new UnauthorizedAppException("The account is not available.", "ACCOUNT_UNAVAILABLE");
        }

        var result = await users.ChangePasswordAsync(user, currentPassword, newPassword);
        if (result.Succeeded)
        {
            await sessions.RevokeAllForUserAsync(user.Id, CancellationToken.None);
            return;
        }

        if (result.Errors.Any(error => error.Code == "PasswordMismatch"))
        {
            throw new ValidationAppException(
                "The current password is incorrect.",
                new Dictionary<string, string[]> { ["currentPassword"] = ["The current password is incorrect."] },
                code: "INVALID_CURRENT_PASSWORD");
        }

        var passwordErrors = PasswordErrors(result.Errors, "newPassword");
        if (passwordErrors.Count > 0)
        {
            throw new ValidationAppException(errors: passwordErrors);
        }

        throw new ValidationAppException("The password could not be changed.");
    }

    public async Task<AuthenticatedAccount> AuthenticateAsync(
        string email, string password, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var user = await users.FindByEmailAsync(email);
        if (user is not { IsActive: true, EmailConfirmed: true })
        {
            throw InvalidCredentials();
        }

        if (await users.IsLockedOutAsync(user))
        {
            throw AccountLocked();
        }

        if (!await users.CheckPasswordAsync(user, password))
        {
            if (users.SupportsUserLockout)
            {
                await users.AccessFailedAsync(user);
                if (await users.IsLockedOutAsync(user))
                {
                    throw AccountLocked();
                }
            }

            throw InvalidCredentials();
        }

        if (users.SupportsUserLockout)
        {
            await users.ResetAccessFailedCountAsync(user);
        }

        return await BuildAccountAsync(
            user.Id,
            user.Email ?? email,
            user.SecurityStamp ?? throw new InvalidOperationException("The account has no security stamp."),
            cancellationToken);
    }

    public async Task<AuthenticatedAccount?> GetActiveAccountAsync(
        Guid userId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var user = await database.Users
            .AsNoTracking()
            .Where(account => account.Id == userId)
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
            return null;
        }

        return await BuildAccountAsync(user.Id, user.Email, user.SecurityStamp, cancellationToken);
    }

    private async Task<AuthenticatedAccount> BuildAccountAsync(
        Guid userId, string email, string securityStamp, CancellationToken cancellationToken)
    {
        var roles = await (
                from userRole in database.UserRoles
                join role in database.Roles on userRole.RoleId equals role.Id
                where userRole.UserId == userId
                select role.Name!)
            .ToArrayAsync(cancellationToken);
        Array.Sort(roles, StringComparer.Ordinal);

        var permissions = await (
                from userRole in database.UserRoles
                join mapping in database.RolePermissions on userRole.RoleId equals mapping.RoleId
                join permission in database.Permissions on mapping.PermissionId equals permission.PermissionId
                where userRole.UserId == userId && permission.IsActive
                select permission.Code)
            .Distinct()
            .ToArrayAsync(cancellationToken);
        Array.Sort(permissions, StringComparer.Ordinal);

        var employee = await database.Set<EmployeeProfile>()
            .AsNoTracking()
            .Where(profile => profile.UserId == userId)
            .Select(profile => new { profile.FullName, profile.DepartmentId })
            .SingleOrDefaultAsync(cancellationToken);

        var displayName = employee?.FullName ?? await database.Set<CandidateProfile>()
            .AsNoTracking()
            .Where(profile => profile.UserId == userId)
            .Select(profile => profile.FullName)
            .SingleOrDefaultAsync(cancellationToken)
            ?? email;

        return new AuthenticatedAccount(
            userId,
            email,
            displayName,
            roles,
            permissions,
            securityStamp,
            employee?.DepartmentId);
    }

    private static void ValidateFullName(string fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName) || fullName.Length > 150)
        {
            throw new ValidationAppException(
                errors: new Dictionary<string, string[]> { ["fullName"] = ["Enter a full name up to 150 characters."] });
        }
    }

    private static void ValidatePasswordLength(string password, string field)
    {
        if (password.Length > 128)
        {
            throw new ValidationAppException(
                errors: new Dictionary<string, string[]> { [field] = ["Passwords must be 15 to 128 characters."] });
        }
    }

    private static Dictionary<string, string[]> PasswordOrEmailValidation(
        IEnumerable<IdentityError> errors, string passwordField, string emailField)
    {
        var grouped = errors
            .GroupBy(error => error.Code.StartsWith("Password", StringComparison.Ordinal) ? passwordField : emailField)
            .ToDictionary(group => group.Key, group => group.Select(error => error.Description).ToArray());

        return grouped;
    }

    private static Dictionary<string, string[]> PasswordErrors(IEnumerable<IdentityError> errors, string field)
    {
        var descriptions = errors
            .Where(error => error.Code.StartsWith("Password", StringComparison.Ordinal))
            .Select(error => error.Description)
            .ToArray();

        return descriptions.Length == 0
            ? new Dictionary<string, string[]>()
            : new Dictionary<string, string[]> { [field] = descriptions };
    }

    private static ConflictAppException DuplicateAccount() =>
        new("An account with that email cannot be registered.", "ACCOUNT_ALREADY_EXISTS");

    private static UnauthorizedAppException InvalidCredentials() =>
        new("The email or password is incorrect.", "INVALID_CREDENTIALS");

    private static TooManyRequestsAppException AccountLocked() =>
        new("Too many failed attempts. Try again later.", "ACCOUNT_LOCKED");

    private static ValidationAppException InvalidPasswordReset() =>
        new(
            "The password reset request is invalid or has expired.",
            code: "INVALID_PASSWORD_RESET");
}
