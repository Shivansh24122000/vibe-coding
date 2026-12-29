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
[Route("api/v1/users")]
[Authorize(Policy = AuthorizationPolicies.PermissionPrefix + PermissionCodes.UsersRead)]
public sealed class UsersController(IUserDirectory directory, IUserAdminService administration) : ControllerBase
{
    [HttpGet]
    public Task<PagedResult<UserSummary>> List([FromQuery] UserDirectoryQuery query, CancellationToken cancellationToken)
    {
        if (query.Sort is not (null or "email" or "fullName") || query.Direction is not (null or "asc" or "desc"))
        {
            throw new ValidationAppException("Use email or fullName for sort and asc or desc for direction.");
        }

        return directory.ListUsersAsync(new(query.Page, query.PageSize, query.Sort, query.Direction,
            query.Search, query.IsActive, query.Role, query.DepartmentId), cancellationToken);
    }

    [HttpGet("reference-data")]
    public Task<UserReferenceData> ReferenceData(CancellationToken cancellationToken) =>
        directory.GetReferenceDataAsync(cancellationToken);

    [HttpGet("{userId:guid}")]
    public async Task<UserSummary> Detail(Guid userId, CancellationToken cancellationToken)
    {
        var user = await directory.GetUserAsync(userId, cancellationToken);
        return Present(user);
    }

    [HttpPost]
    [Authorize(Policy = ManagePolicy)]
    public async Task<IActionResult> Create(CreateStaffRequest request, CancellationToken cancellationToken)
    {
        var user = await administration.CreateUserAsync(new(request.Email, request.EmployeeProfile, request.Roles),
            Actor(), RequestTraceMiddleware.ResolveTraceId(HttpContext), cancellationToken);
        return CreatedAtAction(nameof(Detail), new { userId = user.UserId }, Present(user));
    }

    [HttpPut("{userId:guid}")]
    [Authorize(Policy = ManagePolicy)]
    public async Task<UserSummary> Update(Guid userId, UpdateStaffRequest request, CancellationToken cancellationToken)
    {
        return Present(await administration.UpdateUserAsync(userId, new(request.EmployeeProfile, request.Roles),
            ExpectedVersion(), Actor(), RequestTraceMiddleware.ResolveTraceId(HttpContext), cancellationToken));
    }

    [HttpPatch("{userId:guid}/status")]
    [Authorize(Policy = ManagePolicy)]
    public async Task<UserSummary> Status(Guid userId, StaffStatusRequest request, CancellationToken cancellationToken)
    {
        return Present(await administration.SetUserStatusAsync(userId, request.IsActive!.Value, ExpectedVersion(),
            Actor(), RequestTraceMiddleware.ResolveTraceId(HttpContext), cancellationToken));
    }

    [HttpPost("{userId:guid}/revoke-sessions")]
    [Authorize(Policy = ManagePolicy)]
    public async Task<IActionResult> Revoke(Guid userId, CancellationToken cancellationToken)
    {
        await administration.RevokeSessionsAsync(userId, Actor(), RequestTraceMiddleware.ResolveTraceId(HttpContext),
            cancellationToken);
        return NoContent();
    }

    private const string ManagePolicy = AuthorizationPolicies.PermissionPrefix + PermissionCodes.UsersManage;

    private UserSummary Present(UserDetailResult user)
    {
        Response.Headers.ETag = $"\"{Convert.ToBase64String(user.RowVersion)}\"";
        return new(user.UserId, user.Email, user.IsActive, user.EmailConfirmed, user.Roles, user.EmployeeProfile);
    }

    private Guid Actor() => Guid.TryParse(User.FindFirst(AuthClaims.UserId)?.Value, out var id)
        ? id : throw new UnauthorizedAppException();

    private byte[] ExpectedVersion()
    {
        var value = Request.Headers.IfMatch.ToString();
        if (string.IsNullOrWhiteSpace(value)) throw new PreconditionRequiredAppException();

        if (value.Length == 14 && value.StartsWith('"') && value.EndsWith('"'))
        {
            var bytes = new byte[8];
            if (Convert.TryFromBase64Chars(value.AsSpan(1, 12), bytes, out var length) && length == bytes.Length)
            {
                return bytes;
            }
        }

        throw new PreconditionFailedAppException("Use the current staff account ETag.");
    }
}

public sealed class UserDirectoryQuery
{
    [Range(1, int.MaxValue)]
    public int Page { get; init; } = 1;

    [Range(1, 100)]
    public int PageSize { get; init; } = 20;

    [StringLength(150)]
    public string? Search { get; init; }

    public string? Sort { get; init; }
    public string? Direction { get; init; }
    public bool? IsActive { get; init; }
    public string? Role { get; init; }
    public long? DepartmentId { get; init; }
}

public sealed record CreateStaffRequest(
    [Required, StringLength(254)] string Email,
    [Required] EmployeeProfileInput EmployeeProfile,
    [Required, MaxLength(16)] string[] Roles);

public sealed record UpdateStaffRequest(
    [Required] EmployeeProfileInput EmployeeProfile,
    [Required, MaxLength(16)] string[] Roles);

public sealed record StaffStatusRequest([Required] bool? IsActive);
