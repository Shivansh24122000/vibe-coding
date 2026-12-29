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
[Authorize]
[Route("api/v1/masters/{type}")]
public sealed class MastersController(IMasterDataService masters, IAuthorizationService authorization) : ControllerBase
{
    private const string ManagePolicy = AuthorizationPolicies.PermissionPrefix + PermissionCodes.MastersManage;

    [HttpGet]
    public async Task<PagedResult<MasterResponse>> List(string type, [FromQuery] MasterListRequest query,
        CancellationToken cancellationToken)
    {
        var includeInactive = query.IncludeInactive && (await authorization.AuthorizeAsync(User, ManagePolicy)).Succeeded;
        var list = await masters.ListAsync(type, new(query.Page, query.PageSize, query.Search, includeInactive), cancellationToken);
        return new(list.Items.Select(ToResponse).ToArray(), list.Page, list.PageSize, list.TotalRecords, list.TotalPages);
    }

    [HttpGet("{id:long}")]
    public async Task<MasterResponse> Get(string type, long id, CancellationToken cancellationToken)
    {
        var manage = (await authorization.AuthorizeAsync(User, ManagePolicy)).Succeeded;
        return Present(await masters.GetAsync(type, id, manage, cancellationToken));
    }

    [HttpPost]
    [Authorize(Policy = ManagePolicy)]
    public async Task<IActionResult> Create(string type, CreateMasterRequest request, CancellationToken cancellationToken)
    {
        var value = await masters.SaveAsync(type, null, new(request.Name, request.Code, true), null,
            ResolveActor(), RequestTraceMiddleware.ResolveTraceId(HttpContext), cancellationToken);
        return CreatedAtAction(nameof(Get), new { type, id = value.Id }, Present(value));
    }

    [HttpPut("{id:long}")]
    [Authorize(Policy = ManagePolicy)]
    public async Task<MasterResponse> Update(string type, long id, UpdateMasterRequest request, CancellationToken cancellationToken)
    {
        return Present(await masters.SaveAsync(type, id, new(request.Name, request.Code, request.IsActive!.Value),
            ExpectedVersion(), ResolveActor(), RequestTraceMiddleware.ResolveTraceId(HttpContext), cancellationToken));
    }

    private MasterResponse Present(MasterValue value)
    {
        Response.Headers.ETag = $"\"{Convert.ToBase64String(value.Version)}\"";
        return ToResponse(value);
    }

    private static MasterResponse ToResponse(MasterValue value) => new(value.Id, value.Name, value.Code, value.IsActive);

    private Guid ResolveActor() => Guid.TryParse(User.FindFirst(AuthClaims.UserId)?.Value, out var actor)
        ? actor : throw new UnauthorizedAppException();

    private byte[] ExpectedVersion()
    {
        var value = Request.Headers.IfMatch.ToString();
        if (string.IsNullOrWhiteSpace(value)) throw new PreconditionRequiredAppException();

        var bytes = new byte[8];
        if (value.Length == 14 && value.StartsWith('"') && value.EndsWith('"')
            && Convert.TryFromBase64Chars(value.AsSpan(1, 12), bytes, out var length) && length == bytes.Length)
        {
            return bytes;
        }

        throw new PreconditionFailedAppException("Use the current master value ETag.");
    }
}

public sealed record MasterResponse(long Id, string Name, string? Code, bool IsActive);

public sealed class MasterListRequest
{
    [Range(1, int.MaxValue)]
    public int Page { get; init; } = 1;

    [Range(1, 100)]
    public int PageSize { get; init; } = 20;

    [StringLength(150)]
    public string? Search { get; init; }

    public bool IncludeInactive { get; init; }
}

public sealed record CreateMasterRequest(
    [Required, StringLength(100)] string Name,
    [StringLength(40)] string? Code);

public sealed record UpdateMasterRequest(
    [Required, StringLength(100)] string Name,
    [StringLength(40)] string? Code,
    [Required] bool? IsActive);
