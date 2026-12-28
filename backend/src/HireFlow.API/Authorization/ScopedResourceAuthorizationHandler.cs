using HireFlow.API.Auth;
using HireFlow.Application.Authorization;
using Microsoft.AspNetCore.Authorization;

namespace HireFlow.API.Authorization;

/// <summary>
/// Evaluates permission + ownership/assignment/department/panel scope for an explicitly supplied
/// resource. Claims never include an administrator bypass; the evaluator uses the same
/// default-deny rules for every role.
/// </summary>
public sealed class ScopedResourceAuthorizationHandler
    : AuthorizationHandler<ScopedResourceRequirement, IScopedResource>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        ScopedResourceRequirement requirement,
        IScopedResource resource)
    {
        if (context.User.Identity?.IsAuthenticated == true
            && Guid.TryParse(context.User.FindFirst(AuthClaims.UserId)?.Value, out var userId))
        {
            var permissions = context.User
                .FindAll(AuthClaims.Permission)
                .Select(claim => claim.Value)
                .ToHashSet(StringComparer.Ordinal);
            var roles = context.User
                .FindAll(AuthClaims.Role)
                .Select(claim => claim.Value)
                .ToHashSet(StringComparer.Ordinal);
            long? departmentId = long.TryParse(
                context.User.FindFirst(AuthClaims.DepartmentId)?.Value, out var parsed) ? parsed : null;

            var actor = new ActorAuthorizationContext(userId, permissions, roles, departmentId);
            if (ResourceScopeEvaluator.IsAllowed(actor, resource, requirement.Requirement))
            {
                context.Succeed(requirement);
            }
        }

        return Task.CompletedTask;
    }
}
