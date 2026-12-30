using HireFlow.Application.Admin;

namespace HireFlow.Application.Jobs;

/// <summary>Public career portal query allowlist; only accepting jobs are ever considered.</summary>
public sealed record PublicJobQuery(
    int Page,
    int PageSize,
    string? Sort,
    string? Direction,
    string? Search,
    long? LocationId,
    long? WorkModeId,
    long? SkillId);

/// <summary>Public-safe job card fields; never includes salary, internal workflow or recruiter data.</summary>
public sealed record PublicJobSummary(
    long JobId,
    string Status,
    string Slug,
    string Title,
    long LocationId,
    string LocationName,
    long WorkModeId,
    string WorkModeName,
    int AllocatedVacancies,
    DateTime DeadlineUtc,
    DateTime? PublishedAtUtc,
    int MinExperienceMonths,
    int MaxExperienceMonths,
    IReadOnlyList<PublicJobSkill> Skills);

public sealed record PublicJobSkill(long SkillId, string Name, bool Required);

/// <summary>Public-safe job detail projection; no internal identifiers or compensation fields.</summary>
public sealed record PublicJobDetail(
    long JobId,
    string Status,
    string Slug,
    string Title,
    string Description,
    long LocationId,
    string LocationName,
    long WorkModeId,
    string WorkModeName,
    int AllocatedVacancies,
    DateTime DeadlineUtc,
    DateTime? PublishedAtUtc,
    int MinExperienceMonths,
    int MaxExperienceMonths,
    string DesignationName,
    string EmploymentTypeName,
    IReadOnlyList<PublicJobSkill> Skills);

public sealed record PublicFilterOption(long Id, string Name);

public sealed record PublicJobFilters(
    IReadOnlyList<PublicFilterOption> Locations,
    IReadOnlyList<PublicFilterOption> WorkModes,
    IReadOnlyList<PublicFilterOption> Skills);

public interface IPublicJobService
{
    Task<PagedResult<PublicJobSummary>> ListAsync(
        PublicJobQuery query,
        CancellationToken cancellationToken = default);

    Task<PublicJobDetail> GetBySlugAsync(
        string slug,
        CancellationToken cancellationToken = default);

    Task<PublicJobFilters> GetFiltersAsync(CancellationToken cancellationToken = default);
}
