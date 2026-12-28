namespace HireFlow.Infrastructure.Authorization;

/// <summary>
/// Catalog of permission codes seeded from <see cref="Application.Authorization.PermissionCatalog"/>.
/// </summary>
public sealed class Permission
{
    public int PermissionId { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;
}

/// <summary>
/// Many-to-many mapping between an Identity role and a permission.
/// </summary>
public sealed class RolePermission
{
    public Guid RoleId { get; set; }

    public int PermissionId { get; set; }

    public Permission? Permission { get; set; }
}
