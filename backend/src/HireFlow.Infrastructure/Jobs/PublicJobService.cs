using HireFlow.Application.Admin;
using HireFlow.Application.Common.Exceptions;
using HireFlow.Application.Jobs;
using HireFlow.Domain.Jobs;
using HireFlow.Domain.Organization;
using HireFlow.Domain.Requisitions;
using HireFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HireFlow.Infrastructure.Jobs;

/// <summary>
/// Anonymous career portal reads (FR-05). A job is publicly visible only while its status is
/// Published and its deadline is still in the future; the predicate is enforced directly in every
/// query so worker timing can never expose held, cancelled, draft or expired jobs.
/// </summary>
internal sealed class PublicJobService(
    HireFlowDbContext database,
    TimeProvider timeProvider) : IPublicJobService
{
    public async Task<PagedResult<PublicJobSummary>> ListAsync(PublicJobQuery query,
        CancellationToken cancellationToken = default)
    {
        if (query.Page < 1)
        {
            throw Invalid("page", "Page must be at least 1.");
        }

        if (query.PageSize is < 1 or > 100)
        {
            throw Invalid("pageSize", "Page size must be between 1 and 100.");
        }

        JobRules.ValidatePublicSort(query.Sort, query.Direction);
        ValidateFilterId(query.LocationId, "locationId");
        ValidateFilterId(query.WorkModeId, "workModeId");
        ValidateFilterId(query.SkillId, "skillId");
        var search = NormalizeSearch(query.Search);
        var sort = string.IsNullOrWhiteSpace(query.Sort) ? "publishedAtUtc" : query.Sort;
        var direction = string.IsNullOrWhiteSpace(query.Direction) ? "desc" : query.Direction;
        var now = Now();

        var jobs = database.JobOpenings.AsNoTracking()
            .Where(job => job.Status == JobStatuses.Published && job.DeadlineUtc > now);

        if (query.LocationId is long locationId)
        {
            jobs = jobs.Where(job => job.LocationId == locationId);
        }

        if (query.WorkModeId is long workModeId)
        {
            jobs = jobs.Where(job => job.WorkModeId == workModeId);
        }

        if (query.SkillId is long skillId)
        {
            jobs = jobs.Where(job => database.JobSkills.Any(skill =>
                skill.JobId == job.JobId && skill.SkillId == skillId));
        }

        if (search is not null)
        {
            jobs = jobs.Where(job => job.Title.Contains(search)
                || database.Set<Location>().Any(location => location.LocationId == job.LocationId
                    && location.Name.Contains(search))
                || database.JobSkills.Any(skill => skill.JobId == job.JobId
                    && database.Set<Skill>().Any(master => master.SkillId == skill.SkillId
                        && master.Name.Contains(search))));
        }

        var descending = direction == "desc";
        var ordered = (sort switch
        {
            "deadlineUtc" => descending
                ? jobs.OrderByDescending(job => job.DeadlineUtc)
                : jobs.OrderBy(job => job.DeadlineUtc),
            "title" => descending ? jobs.OrderByDescending(job => job.Title) : jobs.OrderBy(job => job.Title),
            _ => descending
                ? jobs.OrderByDescending(job => job.PublishedAtUtc)
                : jobs.OrderBy(job => job.PublishedAtUtc),
        }).ThenBy(job => job.JobId);

        var total = await jobs.CountAsync(cancellationToken);
        var offset = ((long)query.Page - 1) * query.PageSize;
        if (offset >= total)
        {
            return new([], query.Page, query.PageSize, total, (int)Math.Ceiling((double)total / query.PageSize));
        }

        var page = await ordered.Skip((int)offset).Take(query.PageSize).Select(job => new SummaryRow(
            job.JobId,
            job.Slug,
            job.Title,
            job.LocationId,
            database.Set<Location>().Where(location => location.LocationId == job.LocationId)
                .Select(location => location.Name).FirstOrDefault(),
            job.WorkModeId,
            database.Set<WorkMode>().Where(workMode => workMode.WorkModeId == job.WorkModeId)
                .Select(workMode => workMode.Name).FirstOrDefault(),
            job.AllocatedVacancies,
            job.DeadlineUtc,
            job.PublishedAtUtc,
            database.HiringRequisitions.Where(requisition => requisition.RequisitionId == job.RequisitionId)
                .Select(requisition => requisition.MinExperienceMonths).FirstOrDefault(),
            database.HiringRequisitions.Where(requisition => requisition.RequisitionId == job.RequisitionId)
                .Select(requisition => requisition.MaxExperienceMonths).FirstOrDefault())).ToArrayAsync(cancellationToken);

        var jobIds = page.Select(row => row.JobId).ToArray();
        var skillRows = await database.JobSkills.AsNoTracking()
            .Where(item => jobIds.Contains(item.JobId))
            .Join(database.Set<Skill>().AsNoTracking(), item => item.SkillId, master => master.SkillId,
                (item, master) => new { item.JobId, master.SkillId, master.Name, item.Required })
            .OrderBy(item => item.SkillId)
            .ToArrayAsync(cancellationToken);
        var skillsByJob = skillRows.GroupBy(item => item.JobId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<PublicJobSkill>)group
                    .Select(item => new PublicJobSkill(item.SkillId, item.Name, item.Required))
                    .ToArray());

        var items = page.Select(row => new PublicJobSummary(
            row.JobId,
            JobStatuses.Published,
            row.Slug,
            row.Title,
            row.LocationId,
            row.LocationName ?? string.Empty,
            row.WorkModeId,
            row.WorkModeName ?? string.Empty,
            row.AllocatedVacancies,
            AsUtc(row.DeadlineUtc),
            AsUtc(row.PublishedAtUtc),
            row.MinExperienceMonths,
            row.MaxExperienceMonths,
            skillsByJob.TryGetValue(row.JobId, out var skills) ? skills : [])).ToArray();
        return new(items, query.Page, query.PageSize, total, (int)Math.Ceiling((double)total / query.PageSize));
    }

    public async Task<PublicJobDetail> GetBySlugAsync(string slug, CancellationToken cancellationToken = default)
    {
        var normalized = slug?.Trim().ToLowerInvariant() ?? string.Empty;
        if (normalized.Length == 0)
        {
            throw Missing();
        }

        var now = Now();
        var row = await (from job in database.JobOpenings.AsNoTracking()
            join requisition in database.HiringRequisitions.AsNoTracking()
                on job.RequisitionId equals requisition.RequisitionId
            join location in database.Set<Location>().AsNoTracking() on job.LocationId equals location.LocationId
            join workMode in database.Set<WorkMode>().AsNoTracking() on job.WorkModeId equals workMode.WorkModeId
            join designation in database.Set<Designation>().AsNoTracking()
                on requisition.DesignationId equals designation.DesignationId
            join employmentType in database.Set<EmploymentType>().AsNoTracking()
                on requisition.EmploymentTypeId equals employmentType.EmploymentTypeId
            where job.Slug == normalized
                && job.Status == JobStatuses.Published
                && job.DeadlineUtc > now
            select new DetailRow(
                job.JobId,
                job.Slug,
                job.Title,
                job.Description,
                job.LocationId,
                location.Name,
                job.WorkModeId,
                workMode.Name,
                job.AllocatedVacancies,
                job.DeadlineUtc,
                job.PublishedAtUtc,
                requisition.MinExperienceMonths,
                requisition.MaxExperienceMonths,
                designation.Name,
                employmentType.Name)).SingleOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            throw Missing();
        }

        var skills = await database.JobSkills.AsNoTracking()
            .Where(item => item.JobId == row.JobId)
            .Join(database.Set<Skill>().AsNoTracking(), item => item.SkillId, master => master.SkillId,
                (item, master) => new { master.SkillId, master.Name, item.Required })
            .OrderBy(item => item.SkillId)
            .Select(item => new PublicJobSkill(item.SkillId, item.Name, item.Required))
            .ToArrayAsync(cancellationToken);

        return new PublicJobDetail(
            row.JobId, JobStatuses.Published, row.Slug, row.Title, row.Description, row.LocationId,
            row.LocationName, row.WorkModeId, row.WorkModeName, row.AllocatedVacancies, AsUtc(row.DeadlineUtc),
            AsUtc(row.PublishedAtUtc), row.MinExperienceMonths, row.MaxExperienceMonths, row.DesignationName,
            row.EmploymentTypeName, skills);
    }

    public async Task<PublicJobFilters> GetFiltersAsync(CancellationToken cancellationToken = default)
    {
        var locations = await database.Set<Location>().AsNoTracking()
            .Where(location => location.IsActive)
            .OrderBy(location => location.Name).ThenBy(location => location.LocationId)
            .Select(location => new PublicFilterOption(location.LocationId, location.Name))
            .ToArrayAsync(cancellationToken);
        var workModes = await database.Set<WorkMode>().AsNoTracking()
            .Where(workMode => workMode.IsActive)
            .OrderBy(workMode => workMode.Name).ThenBy(workMode => workMode.WorkModeId)
            .Select(workMode => new PublicFilterOption(workMode.WorkModeId, workMode.Name))
            .ToArrayAsync(cancellationToken);
        var skills = await database.Set<Skill>().AsNoTracking()
            .Where(skill => skill.IsActive)
            .OrderBy(skill => skill.Name).ThenBy(skill => skill.SkillId)
            .Select(skill => new PublicFilterOption(skill.SkillId, skill.Name))
            .ToArrayAsync(cancellationToken);
        return new(locations, workModes, skills);
    }

    private static void ValidateFilterId(long? value, string field)
    {
        if (value is <= 0)
        {
            throw Invalid(field, "Use a positive identifier.");
        }
    }

    private static string? NormalizeSearch(string? search)
    {
        var normalized = search?.Trim();
        if (string.IsNullOrEmpty(normalized))
        {
            return null;
        }

        if (normalized.Length > 150)
        {
            throw Invalid("search", "Search must be 150 characters or fewer.");
        }

        return normalized;
    }

    private static ValidationAppException Invalid(string field, string message) =>
        new("One or more query parameters are invalid.",
            new Dictionary<string, string[]> { [field] = [message] }, "VALIDATION_FAILED");

    private static NotFoundAppException Missing() =>
        new("Job was not found.", "JOB_NOT_FOUND");

    private DateTime Now() => timeProvider.GetUtcNow().UtcDateTime;

    private static DateTime AsUtc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static DateTime? AsUtc(DateTime? value) => value.HasValue ? AsUtc(value.Value) : null;

    private sealed record SummaryRow(
        long JobId,
        string Slug,
        string Title,
        long LocationId,
        string? LocationName,
        long WorkModeId,
        string? WorkModeName,
        int AllocatedVacancies,
        DateTime DeadlineUtc,
        DateTime? PublishedAtUtc,
        int MinExperienceMonths,
        int MaxExperienceMonths);

    private sealed record DetailRow(
        long JobId,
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
        string EmploymentTypeName);
}
