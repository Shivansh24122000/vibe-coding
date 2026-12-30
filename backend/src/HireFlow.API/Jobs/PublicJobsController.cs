using System.ComponentModel.DataAnnotations;
using HireFlow.Application.Admin;
using HireFlow.Application.Jobs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HireFlow.API.Jobs;

/// <summary>
/// Anonymous career portal endpoints from APIReference section 3. Only accepting (Published and
/// unexpired) jobs are ever returned; all other states are concealed with the same 404 response.
/// </summary>
[ApiController]
[Route("api/v1/public/jobs")]
[AllowAnonymous]
public sealed class PublicJobsController(IPublicJobService jobs) : ControllerBase
{
    [HttpGet]
    public Task<PagedResult<PublicJobSummary>> List([FromQuery] PublicJobListQuery query,
        CancellationToken cancellationToken) =>
        jobs.ListAsync(
            new(query.Page, query.PageSize, query.Sort, query.Direction, query.Search, query.LocationId,
                query.WorkModeId, query.SkillId),
            cancellationToken);

    [HttpGet("filters")]
    public Task<PublicJobFilters> Filters(CancellationToken cancellationToken) =>
        jobs.GetFiltersAsync(cancellationToken);

    [HttpGet("{slug}")]
    public Task<PublicJobDetail> Detail(string slug, CancellationToken cancellationToken) =>
        jobs.GetBySlugAsync(slug, cancellationToken);
}

public sealed class PublicJobListQuery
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

    public long? LocationId { get; init; }

    public long? WorkModeId { get; init; }

    public long? SkillId { get; init; }
}
