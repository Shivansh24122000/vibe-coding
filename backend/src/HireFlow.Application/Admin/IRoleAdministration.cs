namespace HireFlow.Application.Admin;

public interface IRoleAdministration
{
    Task<IReadOnlyList<RoleListItem>> ListAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<PermissionOption>> CatalogAsync(CancellationToken cancellationToken);
    Task<RolePermissionDetails> GetAsync(Guid roleId, CancellationToken cancellationToken);
    Task<RolePermissionDetails> UpdateAsync(Guid roleId, IReadOnlyList<int> permissionIds, string expectedVersion,
        Guid actor, string traceId, CancellationToken cancellationToken);
    Task<RolePermissionHistory> HistoryAsync(Guid roleId, long? before, CancellationToken cancellationToken);
}

public sealed record RoleListItem(Guid Id, string Name, int PermissionCount);
public sealed record PermissionOption(int Id, string Code, string Description, bool IsActive);
public sealed record RolePermissionDetails(Guid Id, string Name, IReadOnlyList<int> PermissionIds,
    IReadOnlyList<int> AllowedPermissionIds, IReadOnlyList<int> RequiredPermissionIds, string Version);
public sealed record RolePermissionChange(long Id, Guid? ActorUserId, DateTime OccurredAtUtc, string PermissionCode,
    bool Granted, string TraceId);
public sealed record RolePermissionHistory(IReadOnlyList<RolePermissionChange> Items, long? NextBefore);
