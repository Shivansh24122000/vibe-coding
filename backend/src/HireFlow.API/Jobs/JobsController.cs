using System.ComponentModel.DataAnnotations;
using HireFlow.API.Auth;
using HireFlow.API.Middleware;
using HireFlow.Application.Admin;
using HireFlow.Application.Authorization;
using HireFlow.Application.Common.Exceptions;
using HireFlow.Application.Jobs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace HireFlow.API.Jobs;

/// <summary>
/// Internal job endpoints from APIReference section 3. Route guards enforce coarse permissions;
/// the job service enforces recruiter assignment, department scope, allocation caps (BR-02) and
/// ETag preconditions.
/// </summary>
[ApiController]
[Route("api/v1/jobs")]
[Authorize]
public sealed class JobsController(IJobService jobs) : ControllerBase
{
    private const string ReadPolicy = AuthorizationPolicies.PermissionPrefix + PermissionCodes.JobRead;
    private const string ManagePolicy = AuthorizationPolicies.PermissionPrefix + PermissionCodes.JobManage;

    [HttpGet]
    [Authorize(Policy = ReadPolicy)]
    public Task<PagedResult<JobSummary>> List([FromQuery] JobListQuery query, CancellationToken cancellationToken) =>
        jobs.ListAsync(
            new(query.Page, query.PageSize, query.Sort, query.Direction, query.Status, query.RequisitionId,
                query.LocationId, query.WorkModeId, query.SkillId, query.Search),
            Actor(),
            cancellationToken);

    [HttpGet("recruiter-options")]
    [Authorize(Policy = ReadPolicy)]
    public Task<IReadOnlyList<JobRecruiterView>> RecruiterOptions(CancellationToken cancellationToken) =>
        jobs.GetRecruiterOptionsAsync(Actor(), cancellationToken);

    [HttpGet("{id:long}")]
    [Authorize(Policy = ReadPolicy)]
    public async Task<JobDetail> Detail(long id, CancellationToken cancellationToken) =>
        Present(await jobs.GetAsync(id, Actor(), cancellationToken));

    [HttpPost]
    [Authorize(Policy = ManagePolicy)]
    public async Task<IActionResult> Create(JobContentRequest request, CancellationToken cancellationToken)
    {
        var created = await jobs.CreateAsync(request.ToContent(), Actor(),
            RequestTraceMiddleware.ResolveTraceId(HttpContext), cancellationToken);
        return CreatedAtAction(nameof(Detail), new { id = created.Detail.JobId }, Present(created));
    }

    [HttpPut("{id:long}")]
    [Authorize(Policy = ManagePolicy)]
    public async Task<JobDetail> Update(long id, JobContentRequest request, CancellationToken cancellationToken) =>
        Present(await jobs.UpdateAsync(id, request.ToContent(), ExpectedVersion(), Actor(),
            RequestTraceMiddleware.ResolveTraceId(HttpContext), cancellationToken));

    [HttpPost("{id:long}/publish")]
    [Authorize(Policy = ManagePolicy)]
    public async Task<JobDetail> Publish(long id, CancellationToken cancellationToken) =>
        Present(await jobs.PublishAsync(id, ExpectedVersion(), Actor(),
            RequestTraceMiddleware.ResolveTraceId(HttpContext), cancellationToken));

    [HttpPost("{id:long}/hold")]
    [Authorize(Policy = ManagePolicy)]
    public async Task<JobDetail> Hold(long id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] JobReasonRequest? request,
        CancellationToken cancellationToken) =>
        Present(await jobs.HoldAsync(id, request?.Reason ?? string.Empty, ExpectedVersion(), Actor(),
            RequestTraceMiddleware.ResolveTraceId(HttpContext), cancellationToken));

    [HttpPost("{id:long}/resume")]
    [Authorize(Policy = ManagePolicy)]
    public async Task<JobDetail> Resume(long id, CancellationToken cancellationToken) =>
        Present(await jobs.ResumeAsync(id, ExpectedVersion(), Actor(),
            RequestTraceMiddleware.ResolveTraceId(HttpContext), cancellationToken));

    [HttpPost("{id:long}/close")]
    [Authorize(Policy = ManagePolicy)]
    public async Task<JobDetail> Close(long id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] JobReasonRequest? request,
        CancellationToken cancellationToken) =>
        Present(await jobs.CloseAsync(id, request?.Reason ?? string.Empty, ExpectedVersion(), Actor(),
            RequestTraceMiddleware.ResolveTraceId(HttpContext), cancellationToken));

    [HttpPost("{id:long}/cancel")]
    [Authorize(Policy = ManagePolicy)]
    public async Task<JobDetail> Cancel(long id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] JobReasonRequest? request,
        CancellationToken cancellationToken) =>
        Present(await jobs.CancelAsync(id, request?.Reason ?? string.Empty, ExpectedVersion(), Actor(),
            RequestTraceMiddleware.ResolveTraceId(HttpContext), cancellationToken));

    private JobDetail Present(JobResult result)
    {
        Response.Headers.ETag = $"\"{Convert.ToBase64String(result.RowVersion)}\"";
        return result.Detail;
    }

    private JobActor Actor() => new(ResolveActor(), User.FindAll(AuthClaims.Permission)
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

        throw new PreconditionFailedAppException("Use the current job ETag.");
    }
}

public sealed class JobListQuery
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

    public long? RequisitionId { get; init; }

    public long? LocationId { get; init; }

    public long? WorkModeId { get; init; }

    public long? SkillId { get; init; }
}

public sealed record JobContentRequest(
    long RequisitionId,
    string? Title,
    string? Slug,
    string? Description,
    long LocationId,
    long WorkModeId,
    int AllocatedVacancies,
    DateTime DeadlineUtc,
    long[]? SkillIds,
    long[]? RecruiterIds)
{
    public JobContent ToContent() => new(
        RequisitionId,
        Title ?? string.Empty,
        Slug ?? string.Empty,
        Description ?? string.Empty,
        LocationId,
        WorkModeId,
        AllocatedVacancies,
        DeadlineUtc,
        SkillIds ?? [],
        RecruiterIds ?? []);
}

public sealed record JobReasonRequest(string? Reason);
