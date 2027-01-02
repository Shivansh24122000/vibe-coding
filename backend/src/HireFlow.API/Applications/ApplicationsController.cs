using System.ComponentModel.DataAnnotations;
using HireFlow.API.Auth;
using HireFlow.API.Middleware;
using HireFlow.Application.Admin;
using HireFlow.Application.Applications;
using HireFlow.Application.Authorization;
using HireFlow.Application.Common.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace HireFlow.API.Applications;

/// <summary>
/// Application submission endpoint from APIReference section 4. The candidate identity is always
/// derived from the access token; the application service enforces verification, job eligibility,
/// ready owned resume, duplicate prevention and transactional snapshots/history/audit/outbox.
/// </summary>
[ApiController]
[Route("api/v1/jobs/{jobId:long}/applications")]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class JobApplicationsController(IApplicationService applications) : ControllerBase
{
    private const string ApplyPolicy =
        AuthorizationPolicies.PermissionPrefix + PermissionCodes.ApplicationApply;

    [HttpPost]
    [Authorize(Roles = AppRoles.Candidate, Policy = ApplyPolicy)]
    public async Task<IActionResult> Apply(long jobId, ApplyApplicationRequest request,
        CancellationToken cancellationToken)
    {
        var created = await applications.ApplyAsync(jobId,
            new ApplyCommand(request.ResumeDocumentId, request.Source), Actor(),
            RequestTraceMiddleware.ResolveTraceId(HttpContext), cancellationToken);
        return Created($"/api/v1/applications/{created.ApplicationId}", created);
    }

    private ApplicationActor Actor() => new(ResolveActor(), Permissions());

    private Guid ResolveActor() => Guid.TryParse(User.FindFirst(AuthClaims.UserId)?.Value, out var actor)
        ? actor : throw new UnauthorizedAppException();

    private IReadOnlySet<string> Permissions() => User.FindAll(AuthClaims.Permission)
        .Select(claim => claim.Value)
        .ToHashSet(StringComparer.Ordinal);
}

/// <summary>
/// Internal pipeline and candidate self-service application endpoints from APIReference section 4.
/// Coarse permissions are guarded here and resource scope (assigned recruiter, department manager,
/// owning candidate) is enforced by the application service before count/projection. Detail and
/// action responses carry the rowversion ETag; actions require If-Match (428 missing / 412 stale).
/// </summary>
[ApiController]
[Route("api/v1/applications")]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ApplicationsController(IApplicationService applications) : ControllerBase
{
    private const string ReadPolicy =
        AuthorizationPolicies.PermissionPrefix + PermissionCodes.ApplicationRead;
    private const string ScreenPolicy =
        AuthorizationPolicies.PermissionPrefix + PermissionCodes.ApplicationScreen;
    private const string SelectPolicy =
        AuthorizationPolicies.PermissionPrefix + PermissionCodes.ApplicationSelect;
    private const string ApplyPolicy =
        AuthorizationPolicies.PermissionPrefix + PermissionCodes.ApplicationApply;

    [HttpGet]
    [Authorize(Policy = ReadPolicy)]
    public Task<PagedResult<ApplicationSummary>> List([FromQuery] ApplicationListQueryParams query,
        CancellationToken cancellationToken) =>
        applications.ListAsync(
            new ApplicationQuery(query.Page, query.PageSize, query.Sort, query.Direction, query.Status,
                query.JobId, query.Search), Actor(), cancellationToken);

    [HttpGet("me")]
    [Authorize(Roles = AppRoles.Candidate, Policy = ApplyPolicy)]
    public Task<PagedResult<CandidateApplicationSummary>> ListMine(
        [FromQuery] CandidateApplicationListQueryParams query, CancellationToken cancellationToken) =>
        applications.ListMineAsync(
            new CandidateApplicationQuery(query.Page, query.PageSize, query.Sort, query.Direction),
            Actor(), cancellationToken);

    [HttpGet("{id:long}")]
    public async Task<object> Detail(long id, CancellationToken cancellationToken) =>
        Present(await applications.GetAsync(id, Actor(), cancellationToken));

    [HttpPost("{id:long}/screen")]
    [Authorize(Policy = ScreenPolicy)]
    public async Task<object> Screen(long id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] ApplicationActionRequest? request,
        CancellationToken cancellationToken) =>
        Present(await applications.ScreenAsync(id, ExpectedVersion(), Actor(),
            RequestTraceMiddleware.ResolveTraceId(HttpContext), cancellationToken));

    [HttpPost("{id:long}/shortlist")]
    [Authorize(Policy = ScreenPolicy)]
    public async Task<object> Shortlist(long id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] ApplicationActionRequest? request,
        CancellationToken cancellationToken) =>
        Present(await applications.ShortlistAsync(id, request?.Reason, ExpectedVersion(), Actor(),
            RequestTraceMiddleware.ResolveTraceId(HttpContext), cancellationToken));

    [HttpPost("{id:long}/reject")]
    [Authorize(Policy = ReadPolicy)]
    public async Task<object> Reject(long id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] ApplicationActionRequest? request,
        CancellationToken cancellationToken) =>
        Present(await applications.RejectAsync(id, request?.Reason ?? string.Empty, ExpectedVersion(), Actor(),
            RequestTraceMiddleware.ResolveTraceId(HttpContext), cancellationToken));

    [HttpPost("{id:long}/select")]
    [Authorize(Policy = SelectPolicy)]
    public async Task<object> Select(long id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] ApplicationActionRequest? request,
        CancellationToken cancellationToken) =>
        Present(await applications.SelectAsync(id, request?.Reason ?? string.Empty, ExpectedVersion(), Actor(),
            RequestTraceMiddleware.ResolveTraceId(HttpContext), cancellationToken));

    [HttpPost("{id:long}/withdraw")]
    [Authorize(Roles = AppRoles.Candidate, Policy = ApplyPolicy)]
    public async Task<object> Withdraw(long id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] ApplicationActionRequest? request,
        CancellationToken cancellationToken) =>
        Present(await applications.WithdrawAsync(id, request?.Reason, ExpectedVersion(), Actor(),
            RequestTraceMiddleware.ResolveTraceId(HttpContext), cancellationToken));

    [HttpPost("{id:long}/notes")]
    [Authorize(Policy = ScreenPolicy)]
    public async Task<IActionResult> AddNote(long id, ApplicationNoteRequest request,
        CancellationToken cancellationToken)
    {
        var note = await applications.AddNoteAsync(id, request.Body ?? string.Empty, Actor(),
            RequestTraceMiddleware.ResolveTraceId(HttpContext), cancellationToken);
        return Created($"/api/v1/applications/{id}/notes/{note.NoteId}", note);
    }

    [HttpGet("{id:long}/notes")]
    [Authorize(Policy = ReadPolicy)]
    public Task<IReadOnlyList<ApplicationNoteView>> ListNotes(long id, CancellationToken cancellationToken) =>
        applications.ListNotesAsync(id, Actor(), cancellationToken);

    [HttpGet("{id:long}/history")]
    public Task<ApplicationHistoryResult> History(long id, CancellationToken cancellationToken) =>
        applications.GetHistoryAsync(id, Actor(), cancellationToken);

    private object Present(ApplicationDetailResult result)
    {
        Response.Headers.ETag = $"\"{Convert.ToBase64String(result.RowVersion)}\"";
        return result.Detail;
    }

    private ApplicationActor Actor() => new(ResolveActor(), Permissions());

    private Guid ResolveActor() => Guid.TryParse(User.FindFirst(AuthClaims.UserId)?.Value, out var actor)
        ? actor : throw new UnauthorizedAppException();

    private IReadOnlySet<string> Permissions() => User.FindAll(AuthClaims.Permission)
        .Select(claim => claim.Value)
        .ToHashSet(StringComparer.Ordinal);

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

        throw new PreconditionFailedAppException("Use the current application ETag.");
    }
}

public sealed class ApplicationListQueryParams
{
    [Range(1, int.MaxValue)]
    public int Page { get; init; } = 1;

    [Range(1, 100)]
    public int PageSize { get; init; } = 20;

    [StringLength(50)]
    public string? Sort { get; init; }

    [StringLength(4)]
    public string? Direction { get; init; }

    [StringLength(30)]
    public string? Status { get; init; }

    public long? JobId { get; init; }

    [StringLength(150)]
    public string? Search { get; init; }
}

public sealed class CandidateApplicationListQueryParams
{
    [Range(1, int.MaxValue)]
    public int Page { get; init; } = 1;

    [Range(1, 100)]
    public int PageSize { get; init; } = 20;

    [StringLength(50)]
    public string? Sort { get; init; }

    [StringLength(4)]
    public string? Direction { get; init; }
}

public sealed record ApplyApplicationRequest(long ResumeDocumentId, string? Source);

public sealed record ApplicationActionRequest(string? Reason);

public sealed record ApplicationNoteRequest(string? Body);
