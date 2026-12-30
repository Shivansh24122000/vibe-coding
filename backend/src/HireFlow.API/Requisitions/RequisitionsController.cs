using System.ComponentModel.DataAnnotations;
using HireFlow.API.Auth;
using HireFlow.API.Middleware;
using HireFlow.Application.Admin;
using HireFlow.Application.Authorization;
using HireFlow.Application.Common.Exceptions;
using HireFlow.Application.Requisitions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace HireFlow.API.Requisitions;

/// <summary>
/// Requisition endpoints from APIReference section 3. Route guards enforce coarse permissions;
/// the requisition service enforces ownership, department scope and BR-01 workflow rules.
/// </summary>
[ApiController]
[Route("api/v1/requisitions")]
[Authorize]
public sealed class RequisitionsController(IRequisitionService requisitions) : ControllerBase
{
    private const string ReadPolicy = AuthorizationPolicies.PermissionPrefix + PermissionCodes.RequisitionRead;
    private const string CreatePolicy = AuthorizationPolicies.PermissionPrefix + PermissionCodes.RequisitionCreate;
    private const string ApprovePolicy = AuthorizationPolicies.PermissionPrefix + PermissionCodes.RequisitionApprove;

    [HttpGet]
    [Authorize(Policy = ReadPolicy)]
    public Task<PagedResult<RequisitionSummary>> List([FromQuery] RequisitionListQuery query,
        CancellationToken cancellationToken) =>
        requisitions.ListAsync(
            new(query.Page, query.PageSize, query.Sort, query.Direction, query.Status, query.DepartmentId,
                query.Search, query.FromUtc, query.ToUtc),
            Actor(),
            cancellationToken);

    [HttpGet("{id:long}")]
    [Authorize(Policy = ReadPolicy)]
    public async Task<RequisitionDetail> Detail(long id, CancellationToken cancellationToken) =>
        Present(await requisitions.GetAsync(id, Actor(), cancellationToken));

    [HttpPost]
    [Authorize(Policy = CreatePolicy)]
    public async Task<IActionResult> Create(RequisitionContentRequest request, CancellationToken cancellationToken)
    {
        var created = await requisitions.CreateAsync(request.ToContent(), Actor(),
            RequestTraceMiddleware.ResolveTraceId(HttpContext), cancellationToken);
        return CreatedAtAction(nameof(Detail), new { id = created.Detail.RequisitionId }, Present(created));
    }

    [HttpPut("{id:long}")]
    [Authorize(Policy = CreatePolicy)]
    public async Task<RequisitionDetail> Update(long id, RequisitionContentRequest request,
        CancellationToken cancellationToken) =>
        Present(await requisitions.UpdateAsync(id, request.ToContent(), ExpectedVersion(), Actor(),
            RequestTraceMiddleware.ResolveTraceId(HttpContext), cancellationToken));

    [HttpPost("{id:long}/submit")]
    [Authorize(Policy = CreatePolicy)]
    public async Task<RequisitionDetail> Submit(long id, CancellationToken cancellationToken) =>
        Present(await requisitions.SubmitAsync(id, ExpectedVersion(), Actor(),
            RequestTraceMiddleware.ResolveTraceId(HttpContext), cancellationToken));

    [HttpPost("{id:long}/approve")]
    [Authorize(Policy = ApprovePolicy)]
    public async Task<RequisitionDetail> Approve(long id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] ApproveRequisitionRequest? request,
        CancellationToken cancellationToken) =>
        Present(await requisitions.ApproveAsync(id, request?.Comment, ExpectedVersion(), Actor(),
            RequestTraceMiddleware.ResolveTraceId(HttpContext), cancellationToken));

    [HttpPost("{id:long}/return")]
    [Authorize(Policy = ApprovePolicy)]
    public async Task<RequisitionDetail> Return(long id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] RequisitionReasonRequest? request,
        CancellationToken cancellationToken) =>
        Present(await requisitions.ReturnAsync(id, request?.Reason ?? string.Empty, ExpectedVersion(), Actor(),
            RequestTraceMiddleware.ResolveTraceId(HttpContext), cancellationToken));

    [HttpPost("{id:long}/reject")]
    [Authorize(Policy = ApprovePolicy)]
    public async Task<RequisitionDetail> Reject(long id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] RequisitionReasonRequest? request,
        CancellationToken cancellationToken) =>
        Present(await requisitions.RejectAsync(id, request?.Reason ?? string.Empty, ExpectedVersion(), Actor(),
            RequestTraceMiddleware.ResolveTraceId(HttpContext), cancellationToken));

    [HttpPost("{id:long}/cancel")]
    public async Task<RequisitionDetail> Cancel(long id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] RequisitionReasonRequest? request,
        CancellationToken cancellationToken) =>
        Present(await requisitions.CancelAsync(id, request?.Reason ?? string.Empty, ExpectedVersion(), Actor(),
            RequestTraceMiddleware.ResolveTraceId(HttpContext), cancellationToken));

    [HttpGet("{id:long}/history")]
    [Authorize(Policy = ReadPolicy)]
    public Task<RequisitionHistoryResponse> History(long id, CancellationToken cancellationToken) =>
        requisitions.HistoryAsync(id, Actor(), cancellationToken);

    private RequisitionDetail Present(RequisitionResult result)
    {
        Response.Headers.ETag = $"\"{Convert.ToBase64String(result.RowVersion)}\"";
        return result.Detail;
    }

    private RequisitionActor Actor() => new(ResolveActor(), User.FindAll(AuthClaims.Permission)
        .Select(claim => claim.Value)
        .ToHashSet(StringComparer.Ordinal));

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

        throw new PreconditionFailedAppException("Use the current requisition ETag.");
    }
}

public sealed class RequisitionListQuery
{
    [Range(1, int.MaxValue)]
    public int Page { get; init; } = 1;

    [Range(1, 100)]
    public int PageSize { get; init; } = 20;

    [StringLength(150)]
    public string? Search { get; init; }

    [StringLength(50)]
    public string? Sort { get; init; }

    [StringLength(4)]
    public string? Direction { get; init; }

    [StringLength(20)]
    public string? Status { get; init; }

    public long? DepartmentId { get; init; }

    public DateTime? FromUtc { get; init; }

    public DateTime? ToUtc { get; init; }
}

public sealed record RequisitionContentRequest(
    long DepartmentId,
    long DesignationId,
    long EmploymentTypeId,
    int VacancyCount,
    int MinExperienceMonths,
    int MaxExperienceMonths,
    decimal SalaryMin,
    decimal SalaryMax,
    string? Currency,
    string? Priority,
    string? Reason,
    DateOnly ExpectedJoiningDate,
    long[]? SkillIds)
{
    public RequisitionContent ToContent() => new(
        DepartmentId,
        DesignationId,
        EmploymentTypeId,
        VacancyCount,
        MinExperienceMonths,
        MaxExperienceMonths,
        SalaryMin,
        SalaryMax,
        Currency ?? string.Empty,
        Priority ?? string.Empty,
        Reason ?? string.Empty,
        ExpectedJoiningDate,
        SkillIds ?? []);
}

public sealed record ApproveRequisitionRequest(string? Comment);

public sealed record RequisitionReasonRequest(string? Reason);
