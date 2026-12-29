using System.ComponentModel.DataAnnotations;
using HireFlow.API.Auth;
using HireFlow.API.Middleware;
using HireFlow.Application.Admin;
using HireFlow.Application.Authorization;
using HireFlow.Application.Common.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HireFlow.API.Admin;

[ApiController]
[Route("api/v1/roles")]
[Authorize(Roles = AppRoles.Admin, Policy = AuthorizationPolicies.PermissionPrefix + PermissionCodes.RolesManage)]
public sealed class RolesController(IRoleAdministration roles) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<RoleListItem>> List(CancellationToken cancellationToken) => roles.ListAsync(cancellationToken);

    [HttpGet("/api/v1/permissions")]
    public Task<IReadOnlyList<PermissionOption>> Catalog(CancellationToken cancellationToken) => roles.CatalogAsync(cancellationToken);

    [HttpGet("{id:guid}/permissions")]
    public async Task<RolePermissionsResponse> Permissions(Guid id, CancellationToken cancellationToken) =>
        Present(await roles.GetAsync(id, cancellationToken));

    [HttpPut("{id:guid}/permissions")]
    public async Task<RolePermissionsResponse> Update(Guid id, UpdateRolePermissionsRequest request,
        CancellationToken cancellationToken)
    {
        var ifMatch = Request.Headers.IfMatch.ToString();
        if (string.IsNullOrWhiteSpace(ifMatch)) throw new PreconditionRequiredAppException();
        if (ifMatch.Length != 38 || ifMatch[0] != '"' || ifMatch[^1] != '"'
            || !Guid.TryParseExact(ifMatch.AsSpan(1, 36), "D", out _))
        {
            throw new PreconditionFailedAppException("Use the current role permissions ETag.");
        }

        if (!Guid.TryParse(User.FindFirst(AuthClaims.UserId)?.Value, out var actor))
        {
            throw new UnauthorizedAppException();
        }

        return Present(await roles.UpdateAsync(id, request.PermissionIds, ifMatch[1..^1],
            actor, RequestTraceMiddleware.ResolveTraceId(HttpContext), cancellationToken));
    }

    [HttpGet("{id:guid}/permission-history")]
    [Authorize(Policy = AuthorizationPolicies.PermissionPrefix + PermissionCodes.AuditRead)]
    public Task<RolePermissionHistory> History(Guid id, [FromQuery, Range(1, long.MaxValue)] long? before,
        CancellationToken cancellationToken) => roles.HistoryAsync(id, before, cancellationToken);

    private RolePermissionsResponse Present(RolePermissionDetails role)
    {
        Response.Headers.ETag = $"\"{role.Version}\"";
        return new(role.Id, role.Name, role.PermissionIds, role.AllowedPermissionIds, role.RequiredPermissionIds);
    }
}

public sealed record RolePermissionsResponse(Guid Id, string Name, IReadOnlyList<int> PermissionIds,
    IReadOnlyList<int> AllowedPermissionIds, IReadOnlyList<int> RequiredPermissionIds);

public sealed record UpdateRolePermissionsRequest([Required, MaxLength(256)] int[] PermissionIds);
