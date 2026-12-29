using HireFlow.Application.Admin;
using HireFlow.Application.Authorization;
using HireFlow.Application.Common.Exceptions;
using HireFlow.Application.Common.Interfaces;
using HireFlow.Application.Common.Models;
using HireFlow.Infrastructure.Authorization;
using HireFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HireFlow.Infrastructure.Admin;

internal sealed class RoleAdministration(HireFlowDbContext database, IAuditLogWriter audit) : IRoleAdministration
{
    private const string ObjectType = "Role";
    private const string Grant = "RolePermissionGranted";
    private const string Remove = "RolePermissionRemoved";
    private const int HistoryPageSize = 25;

    public async Task<IReadOnlyList<RoleListItem>> ListAsync(CancellationToken cancellationToken) =>
        await database.Roles.AsNoTracking().OrderBy(role => role.Name).ThenBy(role => role.Id)
            .Select(role => new RoleListItem(role.Id, role.Name ?? "",
                database.RolePermissions.Count(mapping => mapping.RoleId == role.Id)))
            .ToArrayAsync(cancellationToken);

    public async Task<IReadOnlyList<PermissionOption>> CatalogAsync(CancellationToken cancellationToken) =>
        await database.Permissions.AsNoTracking().OrderBy(permission => permission.Code)
            .Select(permission => new PermissionOption(permission.PermissionId, permission.Code,
                permission.Description, permission.IsActive)).ToArrayAsync(cancellationToken);

    public async Task<RolePermissionDetails> GetAsync(Guid roleId, CancellationToken cancellationToken)
    {
        var role = await database.Roles.AsNoTracking().Where(item => item.Id == roleId)
            .Select(item => new
            {
                item.Id,
                item.Name,
                item.ConcurrencyStamp,
                Permissions = database.RolePermissions.Where(mapping => mapping.RoleId == item.Id)
                    .OrderBy(mapping => mapping.PermissionId).Select(mapping => mapping.PermissionId).ToArray(),
            }).SingleOrDefaultAsync(cancellationToken) ?? throw Missing();
        var catalog = await CatalogAsync(cancellationToken);
        return Details(role.Id, role.Name!, role.ConcurrencyStamp!, role.Permissions, catalog);
    }

    public async Task<RolePermissionDetails> UpdateAsync(Guid roleId, IReadOnlyList<int> permissionIds, string expectedVersion,
        Guid actor, string traceId, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var role = await database.Roles.SingleOrDefaultAsync(item => item.Id == roleId, cancellationToken) ?? throw Missing();
        if (!string.Equals(role.ConcurrencyStamp, expectedVersion, StringComparison.Ordinal))
        {
            throw new PreconditionFailedAppException();
        }

        var catalog = await CatalogAsync(cancellationToken);
        var mappings = await database.RolePermissions.Where(mapping => mapping.RoleId == roleId)
            .ToArrayAsync(cancellationToken);
        var current = Details(role.Id, role.Name!, role.ConcurrencyStamp!,
            mappings.Select(mapping => mapping.PermissionId).Order().ToArray(), catalog);
        var requested = permissionIds.ToHashSet();
        if (!requested.IsSubsetOf(current.AllowedPermissionIds) || !requested.IsSupersetOf(current.RequiredPermissionIds))
        {
            throw new ValidationAppException("Select active permissions available for this role and keep its required permissions.",
                code: "ROLE_PERMISSIONS_INVALID");
        }

        var grants = requested.Except(current.PermissionIds).Order().ToArray();
        var removals = mappings.Where(mapping => !requested.Contains(mapping.PermissionId)).ToArray();
        if (grants.Length == 0 && removals.Length == 0)
        {
            return current;
        }

        try
        {
            // Change the existing token-validation stamp for confirmed accounts. Refresh still
            // works and reloads the committed mappings. Pending email links keep their stamps.
            await database.Users.Where(user => user.EmailConfirmed && database.UserRoles.Any(
                    membership => membership.RoleId == roleId && membership.UserId == user.Id))
                .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.SecurityStamp,
                    user => Guid.NewGuid().ToString()), cancellationToken);

            // Claim the revision before changing mappings, including when a role has no members.
            role.ConcurrencyStamp = Guid.NewGuid().ToString();
            await database.SaveChangesAsync(cancellationToken);
            database.RolePermissions.RemoveRange(removals);
            var codes = catalog.ToDictionary(permission => permission.Id, permission => permission.Code);
            foreach (var id in grants)
            {
                database.RolePermissions.Add(new RolePermission { RoleId = roleId, PermissionId = id });
                await StageAuditAsync(roleId, actor, codes[id], true, traceId, cancellationToken);
            }

            foreach (var mapping in removals.OrderBy(mapping => mapping.PermissionId))
            {
                await StageAuditAsync(roleId, actor, codes[mapping.PermissionId], false, traceId, cancellationToken);
            }

            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new PreconditionFailedAppException();
        }

        return current with { PermissionIds = requested.Order().ToArray(), Version = role.ConcurrencyStamp };
    }

    public async Task<RolePermissionHistory> HistoryAsync(Guid roleId, long? before, CancellationToken cancellationToken)
    {
        if (!await database.Roles.AnyAsync(role => role.Id == roleId, cancellationToken)) throw Missing();

        var objectId = roleId.ToString();
        var rows = await database.AuditLogs.AsNoTracking()
            .Where(entry => entry.ObjectType == ObjectType && entry.ObjectId == objectId
                && (entry.Action == Grant || entry.Action == Remove) && (!before.HasValue || entry.AuditId < before))
            .OrderByDescending(entry => entry.AuditId).Take(HistoryPageSize + 1)
            .Select(entry => new RolePermissionChange(entry.AuditId, entry.ActorUserId, DateTime.SpecifyKind(entry.OccurredAtUtc, DateTimeKind.Utc),
                entry.ReasonCode!, entry.Action == Grant, entry.TraceId)).ToArrayAsync(cancellationToken);
        return rows.Length > HistoryPageSize
            ? new(rows[..HistoryPageSize], rows[HistoryPageSize - 1].Id)
            : new(rows, null);
    }

    private Task StageAuditAsync(Guid roleId, Guid actor, string code, bool granted, string traceId,
        CancellationToken cancellationToken) =>
        audit.WriteAsync(new AuditLogEntry(actor, ObjectType, roleId.ToString(), granted ? Grant : Remove,
            granted ? "Absent" : "Granted", granted ? "Granted" : "Absent", code, traceId), cancellationToken);

    private static RolePermissionDetails Details(Guid id, string name, string version, IReadOnlyList<int> mappings,
        IReadOnlyList<PermissionOption> catalog)
    {
        var allowed = catalog.Where(permission => permission.IsActive && PermissionCatalog.IsKnown(permission.Code)
                && (name == AppRoles.Admin || permission.Code is not (PermissionCodes.RolesManage or PermissionCodes.UsersManage))
                && (name != AppRoles.Candidate || PermissionCatalog.RolePermissions[AppRoles.Candidate].Contains(permission.Code)))
            .Select(permission => permission.Id).ToArray();
        var required = name == AppRoles.Admin
            ? catalog.Where(permission => permission.Code == PermissionCodes.RolesManage).Select(permission => permission.Id).ToArray()
            : [];
        return new(id, name, mappings, allowed, required, version);
    }

    private static NotFoundAppException Missing() => new("Role was not found.", "ROLE_NOT_FOUND");
}
