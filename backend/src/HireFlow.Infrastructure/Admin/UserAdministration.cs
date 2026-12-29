using HireFlow.Application.Admin;
using HireFlow.Application.Auth;
using HireFlow.Application.Authorization;
using HireFlow.Application.Common.Exceptions;
using HireFlow.Application.Common.Interfaces;
using HireFlow.Application.Common.Models;
using HireFlow.Domain.Organization;
using HireFlow.Infrastructure.Identity;
using HireFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HireFlow.Infrastructure.Admin;

internal sealed class UserAdministration(
    HireFlowDbContext database,
    UserManager<HireFlowUser> users,
    IAuthSessionService sessions,
    IAuditLogWriter audit,
    IEmailSender emailSender) : UserDirectory(database), IUserAdminService, IStaffInvitationService
{
    private const string InvitationPurpose = "StaffInvitation";

    public async Task<UserDetailResult> CreateUserAsync(CreateStaffAccount command, Guid actorUserId,
        string traceId, CancellationToken cancellationToken)
    {
        var email = StaffAdministration.NormalizeEmail(command.Email);
        var roles = StaffAdministration.NormalizeInternalRoles(command.Roles);
        await using var transaction = await Database.Database.BeginTransactionAsync(cancellationToken);
        var user = new HireFlowUser { Id = Guid.NewGuid(), Email = email, UserName = email };
        var profile = new EmployeeProfile { UserId = user.Id, FullName = "", EmployeeCode = "", CreatedBy = actorUserId };
        try
        {
            await ApplyProfileAsync(profile, command.EmployeeProfile, cancellationToken);
            EnsureSucceeded(await users.CreateAsync(user));
            EnsureSucceeded(await users.AddToRolesAsync(user, roles));
            Database.Add(profile);
            await AuditAsync(user.Id, actorUserId, "StaffCreated", null, null, traceId, cancellationToken);
            await Database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            throw new ConflictAppException("The email or employee code is already in use.", "STAFF_DUPLICATE");
        }

        var token = await users.GenerateUserTokenAsync(user, TokenOptions.DefaultProvider, InvitationPurpose);
        await emailSender.SendStaffInvitationAsync(email, user.Id, token, cancellationToken);
        await transaction.CommitAsync(CancellationToken.None);
        return await GetUserAsync(user.Id, cancellationToken);
    }

    public async Task<UserDetailResult> UpdateUserAsync(Guid userId, UpdateStaffAccount command,
        byte[] expectedRowVersion, Guid actorUserId, string traceId, CancellationToken cancellationToken)
    {
        var roles = StaffAdministration.NormalizeInternalRoles(command.Roles);
        await using var transaction = await Database.Database.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable, cancellationToken);
        var user = await FindStaffAsync(userId, cancellationToken);
        CheckVersion(user, expectedRowVersion);
        var previous = await users.GetRolesAsync(user);
        if (actorUserId == userId && previous.Contains(AppRoles.Admin) && !roles.Contains(AppRoles.Admin))
        {
            throw new ValidationAppException("You cannot remove your own Admin role.");
        }

        var profile = await Database.Set<EmployeeProfile>().SingleOrDefaultAsync(item => item.UserId == userId, cancellationToken);
        if (profile is null)
        {
            profile = new EmployeeProfile { UserId = userId, FullName = "", EmployeeCode = "", CreatedBy = actorUserId };
            Database.Add(profile);
        }
        else
        {
            profile.UpdatedBy = actorUserId;
        }

        try
        {
            await ApplyProfileAsync(profile, command.EmployeeProfile, cancellationToken);
            if (!previous.Order(StringComparer.Ordinal).SequenceEqual(roles))
            {
                EnsureSucceeded(await users.RemoveFromRolesAsync(user, previous.Except(roles)));
                EnsureSucceeded(await users.AddToRolesAsync(user, roles.Except(previous)));
                await InvalidateAsync(user, cancellationToken);
                await AuditAsync(userId, actorUserId, "StaffRolesChanged", null, null, traceId, cancellationToken);
            }
            else
            {
                EnsureSucceeded(await users.UpdateAsync(user));
            }

            await AuditAsync(userId, actorUserId, "StaffUpdated", null, null, traceId, cancellationToken);
            await Database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new PreconditionFailedAppException();
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            throw new ConflictAppException("The employee code is already in use.", "STAFF_DUPLICATE");
        }

        await transaction.CommitAsync(cancellationToken);
        return await GetUserAsync(userId, cancellationToken);
    }

    public async Task<UserDetailResult> SetUserStatusAsync(Guid userId, bool isActive, byte[] expectedRowVersion,
        Guid actorUserId, string traceId, CancellationToken cancellationToken)
    {
        await using var transaction = await Database.Database.BeginTransactionAsync(cancellationToken);
        var user = await FindStaffAsync(userId, cancellationToken);
        CheckVersion(user, expectedRowVersion);
        if (!isActive && userId == actorUserId)
        {
            throw new ValidationAppException("You cannot deactivate your own account.");
        }

        if (user.IsActive != isActive)
        {
            var previous = user.IsActive ? "Active" : "Inactive";
            user.IsActive = isActive;
            // Pending invitations must survive a temporary suspension. They cannot be accepted while inactive.
            if (user.EmailConfirmed)
            {
                await InvalidateAsync(user, cancellationToken);
            }
            else
            {
                EnsureSucceeded(await users.UpdateAsync(user));
            }

            await AuditAsync(userId, actorUserId, "StaffStatusChanged", previous,
                isActive ? "Active" : "Inactive", traceId, cancellationToken);
            await Database.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return await GetUserAsync(userId, cancellationToken);
    }

    public async Task RevokeSessionsAsync(Guid userId, Guid actorUserId, string traceId, CancellationToken cancellationToken)
    {
        await using var transaction = await Database.Database.BeginTransactionAsync(cancellationToken);
        var user = await FindStaffAsync(userId, cancellationToken);
        if (user.EmailConfirmed)
        {
            await InvalidateAsync(user, cancellationToken);
        }

        await AuditAsync(userId, actorUserId, "StaffSessionsRevoked", null, null, traceId, cancellationToken);
        await Database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task AcceptInvitationAsync(Guid userId, string token, string password, string traceId,
        CancellationToken cancellationToken)
    {
        await using var transaction = await Database.Database.BeginTransactionAsync(cancellationToken);
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is not { IsActive: true, EmailConfirmed: false, PasswordHash: null }
            || !await Database.Set<EmployeeProfile>().AnyAsync(profile => profile.UserId == userId, cancellationToken)
            || !await users.VerifyUserTokenAsync(user, TokenOptions.DefaultProvider, InvitationPurpose, token))
        {
            throw InvalidInvitation();
        }

        user.EmailConfirmed = true;
        var result = await users.AddPasswordAsync(user, password);
        if (result.Errors.Any(error => error.Code is "ConcurrencyFailure" or "UserAlreadyHasPassword"))
        {
            throw InvalidInvitation();
        }

        EnsureSucceeded(result);
        await AuditAsync(userId, userId, "StaffInvitationAccepted", "Invited", "Active", traceId, cancellationToken);
        await Database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task ApplyProfileAsync(EmployeeProfile profile, EmployeeProfileInput input, CancellationToken cancellationToken)
    {
        var (name, code) = StaffAdministration.NormalizeProfile(input.FullName, input.EmployeeCode);
        if (!await Database.Set<Department>().AnyAsync(item => item.DepartmentId == input.DepartmentId
                && (item.IsActive || item.DepartmentId == profile.DepartmentId), cancellationToken)
            || !await Database.Set<Designation>().AnyAsync(item => item.DesignationId == input.DesignationId
                && (item.IsActive || item.DesignationId == profile.DesignationId), cancellationToken))
        {
            throw new ValidationAppException("Select a valid department and designation.");
        }

        var visited = new HashSet<long> { profile.EmployeeId };
        for (var managerId = input.ManagerId; managerId.HasValue;)
        {
            var manager = await Database.Set<EmployeeProfile>().Where(item => item.EmployeeId == managerId)
                .Select(item => new { item.EmployeeId, item.ManagerId }).SingleOrDefaultAsync(cancellationToken);
            if (manager is null || !visited.Add(manager.EmployeeId))
            {
                throw new ValidationAppException("Select a valid manager outside this employee's reporting chain.");
            }

            managerId = manager.ManagerId;
        }

        profile.FullName = name;
        profile.EmployeeCode = code;
        profile.DepartmentId = input.DepartmentId;
        profile.DesignationId = input.DesignationId;
        profile.ManagerId = input.ManagerId;
    }

    private async Task<HireFlowUser> FindStaffAsync(Guid userId, CancellationToken cancellationToken)
    {
        await GetUserAsync(userId, cancellationToken);
        return await users.FindByIdAsync(userId.ToString())
            ?? throw new NotFoundAppException("Staff account was not found.");
    }

    private async Task InvalidateAsync(HireFlowUser user, CancellationToken cancellationToken)
    {
        if (user.EmailConfirmed)
        {
            EnsureSucceeded(await users.UpdateSecurityStampAsync(user));
        }
        await sessions.RevokeAllForUserAsync(user.Id, cancellationToken);
    }

    private Task AuditAsync(Guid userId, Guid actor, string action, string? previous, string? next,
        string traceId, CancellationToken cancellationToken) =>
        audit.WriteAsync(new AuditLogEntry(actor, "User", userId.ToString(), action, previous, next, null, traceId), cancellationToken);

    private static void CheckVersion(HireFlowUser user, byte[] expected)
    {
        if (!user.RowVersion.AsSpan().SequenceEqual(expected))
        {
            throw new PreconditionFailedAppException();
        }
    }

    private static void EnsureSucceeded(IdentityResult result)
    {
        if (result.Succeeded) return;
        if (result.Errors.Any(error => error.Code == "ConcurrencyFailure")) throw new PreconditionFailedAppException();
        if (result.Errors.Any(error => error.Code is "DuplicateEmail" or "DuplicateUserName"))
            throw new ConflictAppException("The email is already in use.", "STAFF_DUPLICATE");

        var errors = result.Errors.GroupBy(error => error.Code.StartsWith("Password", StringComparison.Ordinal) ? "password" : "account")
            .ToDictionary(group => group.Key, group => group.Select(error => error.Description).ToArray());
        throw new ValidationAppException(errors: errors);
    }

    private static ValidationAppException InvalidInvitation() =>
        new("The staff invitation is invalid, expired, or already used.", code: "INVALID_STAFF_INVITATION");
}
