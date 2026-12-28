using HireFlow.API.Auth;
using HireFlow.Application.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace HireFlow.API.Authorization;

/// <summary>
/// Resolves permission policy names to claim requirements without registering every code
/// individually. Unknown permission codes and workflow-scoped policy names return null so
/// authorization fails closed.
/// </summary>
public sealed class PermissionPolicyProvider : IAuthorizationPolicyProvider
{
    private readonly DefaultAuthorizationPolicyProvider _fallback;

    public PermissionPolicyProvider(IOptions<AuthorizationOptions> options)
    {
        _fallback = new DefaultAuthorizationPolicyProvider(options);
    }

    public Task<AuthorizationPolicy> GetDefaultPolicyAsync() => _fallback.GetDefaultPolicyAsync();

    public Task<AuthorizationPolicy?> GetFallbackPolicyAsync() => _fallback.GetFallbackPolicyAsync();

    public Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (policyName.StartsWith(AuthorizationPolicies.PermissionPrefix, StringComparison.Ordinal))
        {
            var code = policyName[AuthorizationPolicies.PermissionPrefix.Length..];
            if (!PermissionCatalog.IsKnown(code))
            {
                return Task.FromResult<AuthorizationPolicy?>(null);
            }

            var policy = new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .RequireClaim(AuthClaims.Permission, code)
                .Build();
            return Task.FromResult<AuthorizationPolicy?>(policy);
        }

        if (policyName.StartsWith(AuthorizationPolicies.ScopedPermissionPrefix, StringComparison.Ordinal))
        {
            var remainder = policyName[AuthorizationPolicies.ScopedPermissionPrefix.Length..];
            var separator = remainder.LastIndexOf(':');
            if (separator <= 0)
            {
                return Task.FromResult<AuthorizationPolicy?>(null);
            }

            var code = remainder[..separator];
            var kindText = remainder[(separator + 1)..];
            if (!PermissionCatalog.IsKnown(code)
                || !Enum.TryParse<ResourceScopeKind>(kindText, ignoreCase: false, out var kind)
                || kind == ResourceScopeKind.Workflow)
            {
                // Workflow-scoped checks need allowed states from the resource and are authorized
                // imperatively with ResourceScopeEvaluator rather than by a bare policy name.
                return Task.FromResult<AuthorizationPolicy?>(null);
            }

            var policy = new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .AddRequirements(new ScopedResourceRequirement(new ScopedPermissionRequirement(code, kind)))
                .Build();
            return Task.FromResult<AuthorizationPolicy?>(policy);
        }

        return _fallback.GetPolicyAsync(policyName);
    }
}

public sealed class ScopedResourceRequirement(ScopedPermissionRequirement requirement) : IAuthorizationRequirement
{
    public ScopedPermissionRequirement Requirement { get; } = requirement;
}
