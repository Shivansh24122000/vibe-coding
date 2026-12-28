using System.Diagnostics.CodeAnalysis;

namespace HireFlow.Application.Authorization;

/// <summary>
/// Resource scope dimensions evaluated together with a permission. Every check is additive:
/// a role or permission never bypasses ownership, assignment, department, panel or workflow rules.
/// </summary>
public enum ResourceScopeKind
{
    Ownership,
    RecruiterAssignment,
    Department,
    PanelAssignment,
    Workflow,
}

/// <summary>
/// Minimal view of a protected resource needed to evaluate resource-scoped authorization.
/// Future domain queries project into this contract; the resource is never accepted from the
/// request body as an authorization input.
/// </summary>
public interface IScopedResource
{
    Guid? OwnerUserId { get; }

    IReadOnlyCollection<Guid> AssignedRecruiterUserIds { get; }

    long? DepartmentId { get; }

    IReadOnlyCollection<Guid> PanelUserIds { get; }

    string? WorkflowState { get; }
}

/// <summary>
/// A permission together with the scope dimension that must be satisfied for the loaded resource.
/// </summary>
public sealed record ScopedPermissionRequirement(
    string Permission,
    ResourceScopeKind Kind,
    IReadOnlyCollection<string>? AllowedWorkflowStates = null);

/// <summary>
/// Actor facts derived from the validated access token and, where applicable, server-side
/// scope lookup. DepartmentId is resolved from the employee profile and is null when unknown,
/// which makes department-scoped checks fail closed.
/// </summary>
public sealed record ActorAuthorizationContext(
    Guid UserId,
    IReadOnlySet<string> Permissions,
    IReadOnlySet<string> Roles,
    long? DepartmentId = null);

/// <summary>
/// Pure default-deny evaluation of permission + resource scope. It intentionally contains no
/// administrator bypass and no role-name shortcuts.
/// </summary>
public static class ResourceScopeEvaluator
{
    public static bool IsAllowed(
        ActorAuthorizationContext actor,
        [NotNullWhen(true)] IScopedResource? resource,
        ScopedPermissionRequirement requirement)
    {
        if (resource is null || string.IsNullOrWhiteSpace(requirement.Permission))
        {
            return false;
        }

        if (!actor.Permissions.Contains(requirement.Permission))
        {
            return false;
        }

        return requirement.Kind switch
        {
            ResourceScopeKind.Ownership =>
                resource.OwnerUserId is { } owner && owner == actor.UserId,
            ResourceScopeKind.RecruiterAssignment =>
                resource.AssignedRecruiterUserIds.Contains(actor.UserId),
            ResourceScopeKind.Department =>
                actor.DepartmentId is { } departmentId && resource.DepartmentId == departmentId,
            ResourceScopeKind.PanelAssignment =>
                resource.PanelUserIds.Contains(actor.UserId),
            ResourceScopeKind.Workflow =>
                !string.IsNullOrWhiteSpace(resource.WorkflowState)
                && requirement.AllowedWorkflowStates is { Count: > 0 } allowed
                && allowed.Contains(resource.WorkflowState, StringComparer.Ordinal),
            _ => false,
        };
    }
}

/// <summary>
/// Stable policy names recognized by the API's permission policy provider.
/// </summary>
public static class AuthorizationPolicies
{
    public const string PermissionPrefix = "perm:";
    public const string ScopedPermissionPrefix = "perm-scope:";

    public static string Permission(string code) => PermissionPrefix + code;

    public static string ScopedPermission(string code, ResourceScopeKind kind) =>
        $"{ScopedPermissionPrefix}{code}:{kind}";
}
