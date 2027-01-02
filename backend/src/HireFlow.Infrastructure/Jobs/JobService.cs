using System.Data;
using System.Text.Json;
using HireFlow.Application.Admin;
using HireFlow.Application.Authorization;
using HireFlow.Application.Common.Exceptions;
using HireFlow.Application.Common.Interfaces;
using HireFlow.Application.Common.Models;
using HireFlow.Application.Jobs;
using HireFlow.Domain.Applications;
using HireFlow.Domain.Jobs;
using HireFlow.Domain.Organization;
using HireFlow.Domain.Requisitions;
using HireFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HireFlow.Infrastructure.Jobs;

/// <summary>
/// Implements FR-04 / BR-02. Job creation and modification lock the funding requisition row so the
/// sum of non-cancelled job allocations can never exceed the approved vacancy count. Every state
/// transition writes audit and durable outbox rows in the same transaction; recruiters only see
/// and manage jobs they are assigned to, while managers read jobs for their department.
/// </summary>
internal sealed class JobService(
    HireFlowDbContext database,
    IAuditLogWriter audit,
    IOutboxWriter outbox,
    TimeProvider timeProvider) : IJobService
{
    private const string ObjectType = "JobOpening";

    private static readonly string[] SortFields =
    [
        "jobNo", "title", "status", "deadlineUtc", "publishedAtUtc", "createdAtUtc", "updatedAtUtc",
        "allocatedVacancies",
    ];

    public async Task<PagedResult<JobSummary>> ListAsync(JobQuery query, JobActor actor,
        CancellationToken cancellationToken = default)
    {
        RequireRead(actor);
        ValidatePage(query.Page, query.PageSize);
        var scope = await ResolveScopeAsync(actor, cancellationToken);
        var rows = ApplyScope(database.JobOpenings.AsNoTracking(), scope);

        if (query.RequisitionId.HasValue)
        {
            rows = rows.Where(job => job.RequisitionId == query.RequisitionId.Value);
        }

        if (query.LocationId.HasValue)
        {
            rows = rows.Where(job => job.LocationId == query.LocationId.Value);
        }

        if (query.WorkModeId.HasValue)
        {
            rows = rows.Where(job => job.WorkModeId == query.WorkModeId.Value);
        }

        if (query.SkillId.HasValue)
        {
            var skillId = query.SkillId.Value;
            rows = rows.Where(job => database.JobSkills.Any(item => item.JobId == job.JobId && item.SkillId == skillId));
        }

        var status = query.Status?.Trim();
        if (!string.IsNullOrEmpty(status))
        {
            if (!JobStatuses.All.Contains(status, StringComparer.Ordinal))
            {
                throw Invalid("status", "Use a canonical job status.");
            }

            rows = rows.Where(job => job.Status == status);
        }

        var search = query.Search?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            if (search.Length > 150)
            {
                throw Invalid("search", "Search must be 150 characters or fewer.");
            }

            rows = rows.Where(job => job.Title.Contains(search)
                || job.JobNo.Contains(search)
                || job.Slug.Contains(search)
                || database.Set<Location>().Any(location => location.LocationId == job.LocationId
                    && location.Name.Contains(search))
                || database.JobSkills.Any(skill => skill.JobId == job.JobId
                    && database.Set<Skill>().Any(master => master.SkillId == skill.SkillId
                        && master.Name.Contains(search))));
        }

        var sort = string.IsNullOrWhiteSpace(query.Sort) ? "createdAtUtc" : query.Sort;
        var direction = string.IsNullOrWhiteSpace(query.Direction) ? "desc" : query.Direction;
        if (!SortFields.Contains(sort, StringComparer.Ordinal))
        {
            throw Invalid("sort",
                "Use jobNo, title, status, deadlineUtc, publishedAtUtc, createdAtUtc, updatedAtUtc or allocatedVacancies.");
        }

        if (direction is not ("asc" or "desc"))
        {
            throw Invalid("direction", "Use asc or desc.");
        }

        var descending = direction == "desc";
        var ordered = (sort switch
        {
            "jobNo" => descending ? rows.OrderByDescending(job => job.JobNo) : rows.OrderBy(job => job.JobNo),
            "title" => descending ? rows.OrderByDescending(job => job.Title) : rows.OrderBy(job => job.Title),
            "status" => descending ? rows.OrderByDescending(job => job.Status) : rows.OrderBy(job => job.Status),
            "deadlineUtc" => descending
                ? rows.OrderByDescending(job => job.DeadlineUtc)
                : rows.OrderBy(job => job.DeadlineUtc),
            "publishedAtUtc" => descending
                ? rows.OrderByDescending(job => job.PublishedAtUtc)
                : rows.OrderBy(job => job.PublishedAtUtc),
            "updatedAtUtc" => descending
                ? rows.OrderByDescending(job => job.UpdatedAtUtc)
                : rows.OrderBy(job => job.UpdatedAtUtc),
            "allocatedVacancies" => descending
                ? rows.OrderByDescending(job => job.AllocatedVacancies)
                : rows.OrderBy(job => job.AllocatedVacancies),
            _ => descending ? rows.OrderByDescending(job => job.CreatedAtUtc) : rows.OrderBy(job => job.CreatedAtUtc),
        }).ThenBy(job => job.JobId);

        var total = await rows.CountAsync(cancellationToken);
        var offset = ((long)query.Page - 1) * query.PageSize;
        if (offset >= total)
        {
            return new([], query.Page, query.PageSize, total, (int)Math.Ceiling((double)total / query.PageSize));
        }

        var page = await ordered.Skip((int)offset).Take(query.PageSize).Select(job => new SummaryRow(
            job.JobId,
            job.JobNo,
            job.RequisitionId,
            database.HiringRequisitions.Where(requisition => requisition.RequisitionId == job.RequisitionId)
                .Select(requisition => requisition.RequestNo).FirstOrDefault(),
            job.Title,
            job.Slug,
            job.Status,
            job.LocationId,
            database.Set<Location>().Where(location => location.LocationId == job.LocationId)
                .Select(location => location.Name).FirstOrDefault(),
            job.WorkModeId,
            database.Set<WorkMode>().Where(workMode => workMode.WorkModeId == job.WorkModeId)
                .Select(workMode => workMode.Name).FirstOrDefault(),
            job.AllocatedVacancies,
            job.DeadlineUtc,
            job.PublishedAtUtc,
            job.CreatedAtUtc,
            job.UpdatedAtUtc)).ToArrayAsync(cancellationToken);

        var items = page.Select(row => new JobSummary(
            row.JobId, row.JobNo, row.RequisitionId, row.RequestNo ?? string.Empty, row.Title, row.Slug,
            row.Status, row.LocationId, row.LocationName ?? string.Empty, row.WorkModeId,
            row.WorkModeName ?? string.Empty, row.AllocatedVacancies, AsUtc(row.DeadlineUtc),
            AsUtc(row.PublishedAtUtc), AsUtc(row.CreatedAtUtc), AsUtc(row.UpdatedAtUtc))).ToArray();
        return new(items, query.Page, query.PageSize, total, (int)Math.Ceiling((double)total / query.PageSize));
    }

    public async Task<JobResult> GetAsync(long jobId, JobActor actor,
        CancellationToken cancellationToken = default)
    {
        RequireRead(actor);
        var scope = await ResolveScopeAsync(actor, cancellationToken);
        var visible = await ApplyScope(database.JobOpenings.AsNoTracking(), scope)
            .AnyAsync(job => job.JobId == jobId, cancellationToken);
        if (!visible)
        {
            throw Missing();
        }

        return await LoadResultAsync(jobId, actor, cancellationToken);
    }

    public async Task<IReadOnlyList<JobRecruiterView>> GetRecruiterOptionsAsync(JobActor actor,
        CancellationToken cancellationToken = default)
    {
        RequireRead(actor);
        var rows = await (from employee in database.Set<EmployeeProfile>().AsNoTracking()
            join user in database.Users.AsNoTracking() on employee.UserId equals user.Id
            join userRole in database.UserRoles.AsNoTracking() on employee.UserId equals userRole.UserId
            join role in database.Roles.AsNoTracking() on userRole.RoleId equals role.Id
            where user.IsActive && role.Name == AppRoles.Recruiter
            select new { employee.EmployeeId, employee.FullName })
            .Distinct()
            .OrderBy(item => item.FullName)
            .ThenBy(item => item.EmployeeId)
            .ToArrayAsync(cancellationToken);
        return rows.Select(item => new JobRecruiterView(item.EmployeeId, item.FullName)).ToArray();
    }

    public async Task<JobResult> CreateAsync(JobContent content, JobActor actor, string traceId,
        CancellationToken cancellationToken = default)
    {
        Require(actor, PermissionCodes.JobManage);
        var normalized = JobRules.NormalizeAndValidate(content);
        _ = await FindActorEmployeeAsync(actor.UserId, cancellationToken)
            ?? throw new ForbiddenAppException("An employee profile is required to create jobs.",
                "JOB_SCOPE_REQUIRED");
        await ValidateActiveMastersAsync(normalized, cancellationToken);
        var now = Now();
        for (var attempt = 0; ; attempt++)
        {
            await using var transaction = await database.Database.BeginTransactionAsync(
                IsolationLevel.Serializable, cancellationToken);
            try
            {
                var requisition = await LockAndLoadRequisitionAsync(normalized.RequisitionId, cancellationToken)
                    ?? throw new NotFoundAppException("Requisition was not found.", "REQUISITION_NOT_FOUND");
                if (requisition.Status != RequisitionStatuses.Approved)
                {
                    throw new ConflictAppException(
                        "Jobs can only be created against an approved requisition.",
                        "JOB_REQUISITION_NOT_APPROVED");
                }

                if (await database.JobOpenings.AsNoTracking()
                    .AnyAsync(job => job.Slug == normalized.Slug, cancellationToken))
                {
                    throw new ConflictAppException("That job slug is already in use.", "JOB_SLUG_TAKEN");
                }

                var allocated = await SumAllocatedAsync(normalized.RequisitionId, null, cancellationToken);
                if (allocated + normalized.AllocatedVacancies > requisition.VacancyCount)
                {
                    throw new ConflictAppException(
                        "Total job allocations would exceed the approved requisition vacancy count.",
                        "JOB_ALLOCATION_EXCEEDED");
                }

                var job = new JobOpening
                {
                    RequisitionId = normalized.RequisitionId,
                    JobNo = await NextJobNoAsync(now.Year, cancellationToken),
                    Slug = normalized.Slug,
                    Title = normalized.Title,
                    Description = normalized.Description,
                    LocationId = normalized.LocationId,
                    WorkModeId = normalized.WorkModeId,
                    AllocatedVacancies = normalized.AllocatedVacancies,
                    DeadlineUtc = normalized.DeadlineUtc,
                    Status = JobStatuses.Draft,
                    CreatedBy = actor.UserId,
                };
                foreach (var skillId in normalized.SkillIds)
                {
                    job.Skills.Add(new JobSkill { SkillId = skillId, Required = true });
                }

                foreach (var employeeId in normalized.RecruiterIds)
                {
                    job.Recruiters.Add(new JobRecruiter { EmployeeId = employeeId });
                }

                database.JobOpenings.Add(job);
                await database.SaveChangesAsync(cancellationToken);
                await audit.WriteAsync(new AuditLogEntry(actor.UserId, ObjectType, job.JobId.ToString(),
                    "JobCreated", null, JobStatuses.Draft, null, traceId), cancellationToken);
                await database.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return await LoadResultAsync(job.JobId, actor, cancellationToken);
            }
            catch (DbUpdateException exception) when (
                exception.InnerException is SqlException { Number: 2601 or 2627 } && attempt < 2)
            {
                // Concurrent creates can pick the same JobNo before the unique index rejects one;
                // discard the failed attempt and retry with the next number in a fresh transaction.
                database.ChangeTracker.Clear();
            }
            catch (DbUpdateException exception) when (
                exception.InnerException is SqlException { Number: 2601 or 2627 })
            {
                throw new ConflictAppException("That job slug is already in use.", "JOB_SLUG_TAKEN");
            }
        }
    }

    public async Task<JobResult> UpdateAsync(long jobId, JobContent content, byte[] expectedVersion,
        JobActor actor, string traceId, CancellationToken cancellationToken = default)
    {
        Require(actor, PermissionCodes.JobManage);
        var normalized = JobRules.NormalizeAndValidate(content);
        var employee = await FindActorEmployeeAsync(actor.UserId, cancellationToken);
        if (employee is null)
        {
            throw new ForbiddenAppException("An employee profile is required to manage jobs.",
                "JOB_SCOPE_REQUIRED");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);
        var job = await database.JobOpenings.Include(item => item.Skills).Include(item => item.Recruiters)
            .SingleOrDefaultAsync(item => item.JobId == jobId, cancellationToken);
        if (job is null || !job.Recruiters.Any(item => item.EmployeeId == employee.EmployeeId))
        {
            throw Missing();
        }

        if (normalized.RequisitionId != job.RequisitionId)
        {
            throw new ValidationAppException(
                "One or more job fields are invalid.",
                new Dictionary<string, string[]>
                {
                    ["requisitionId"] = ["A job cannot be moved to a different requisition."],
                },
                "JOB_INVALID");
        }

        CheckVersion(job.RowVersion, expectedVersion);
        var previousStatus = job.Status;
        var previousDescription = job.Description;
        try
        {
            job.Revise(normalized.Title, normalized.Slug, normalized.Description, normalized.LocationId,
                normalized.WorkModeId, normalized.AllocatedVacancies, normalized.DeadlineUtc);
        }
        catch (JobStateException exception)
        {
            throw TransitionConflict(exception);
        }

        await ValidateActiveMastersAsync(normalized, cancellationToken);
        var requisition = await LockAndLoadRequisitionAsync(job.RequisitionId, cancellationToken)
            ?? throw new NotFoundAppException("Requisition was not found.", "REQUISITION_NOT_FOUND");
        if (requisition.Status != RequisitionStatuses.Approved)
        {
            throw new ConflictAppException(
                "Jobs can only be managed against an approved requisition.",
                "JOB_REQUISITION_NOT_APPROVED");
        }

        var allocated = await SumAllocatedAsync(job.RequisitionId, job.JobId, cancellationToken);
        if (allocated + normalized.AllocatedVacancies > requisition.VacancyCount)
        {
            throw new ConflictAppException(
                "Total job allocations would exceed the approved requisition vacancy count.",
                "JOB_ALLOCATION_EXCEEDED");
        }

        if (await database.JobOpenings.AsNoTracking().AnyAsync(other =>
                other.JobId != job.JobId && other.Slug == normalized.Slug, cancellationToken))
        {
            throw new ConflictAppException("That job slug is already in use.", "JOB_SLUG_TAKEN");
        }

        var wantedSkills = normalized.SkillIds.ToHashSet();
        foreach (var removed in job.Skills.Where(skill => !wantedSkills.Contains(skill.SkillId)).ToArray())
        {
            database.JobSkills.Remove(removed);
        }

        var presentSkills = job.Skills.Select(skill => skill.SkillId).ToHashSet();
        foreach (var added in normalized.SkillIds.Where(skillId => !presentSkills.Contains(skillId)))
        {
            job.Skills.Add(new JobSkill { SkillId = added, Required = true });
        }

        var wantedRecruiters = normalized.RecruiterIds.ToHashSet();
        foreach (var removed in job.Recruiters.Where(item => !wantedRecruiters.Contains(item.EmployeeId)).ToArray())
        {
            database.JobRecruiters.Remove(removed);
        }

        var presentRecruiters = job.Recruiters.Select(item => item.EmployeeId).ToHashSet();
        foreach (var added in normalized.RecruiterIds.Where(employeeId => !presentRecruiters.Contains(employeeId)))
        {
            job.Recruiters.Add(new JobRecruiter { EmployeeId = added });
        }

        job.UpdatedBy = actor.UserId;
        await audit.WriteAsync(new AuditLogEntry(actor.UserId, ObjectType, job.JobId.ToString(),
            "JobUpdated", previousStatus, job.Status, null, traceId), cancellationToken);
        if (job.PublishedAtUtc.HasValue
            && !string.Equals(previousDescription, job.Description, StringComparison.Ordinal))
        {
            await audit.WriteAsync(new AuditLogEntry(actor.UserId, ObjectType, job.JobId.ToString(),
                "JobDescriptionChanged", previousStatus, job.Status, "DescriptionChanged", traceId),
                cancellationToken);
        }

        try
        {
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new PreconditionFailedAppException("Use the current job ETag.");
        }
        catch (DbUpdateException exception) when (
            exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            throw new ConflictAppException("That job slug is already in use.", "JOB_SLUG_TAKEN");
        }

        return await LoadResultAsync(jobId, actor, cancellationToken);
    }

    public Task<JobResult> PublishAsync(long jobId, byte[] expectedVersion, JobActor actor, string traceId,
        CancellationToken cancellationToken = default) =>
        TransitionAsync(jobId, "publish", null, false, expectedVersion, actor, traceId, cancellationToken);

    public Task<JobResult> HoldAsync(long jobId, string reason, byte[] expectedVersion, JobActor actor,
        string traceId, CancellationToken cancellationToken = default) =>
        TransitionAsync(jobId, "hold", reason, true, expectedVersion, actor, traceId, cancellationToken);

    public Task<JobResult> ResumeAsync(long jobId, byte[] expectedVersion, JobActor actor, string traceId,
        CancellationToken cancellationToken = default) =>
        TransitionAsync(jobId, "resume", null, false, expectedVersion, actor, traceId, cancellationToken);

    public Task<JobResult> CloseAsync(long jobId, string reason, byte[] expectedVersion, JobActor actor,
        string traceId, CancellationToken cancellationToken = default) =>
        TransitionAsync(jobId, "close", reason, true, expectedVersion, actor, traceId, cancellationToken);

    public Task<JobResult> CancelAsync(long jobId, string reason, byte[] expectedVersion, JobActor actor,
        string traceId, CancellationToken cancellationToken = default) =>
        TransitionAsync(jobId, "cancel", reason, true, expectedVersion, actor, traceId, cancellationToken);

    private async Task<JobResult> TransitionAsync(long jobId, string action, string? reason, bool reasonRequired,
        byte[] expectedVersion, JobActor actor, string traceId, CancellationToken cancellationToken)
    {
        Require(actor, PermissionCodes.JobManage);
        var employee = await FindActorEmployeeAsync(actor.UserId, cancellationToken);
        if (employee is null)
        {
            throw new ForbiddenAppException("An employee profile is required to manage jobs.",
                "JOB_SCOPE_REQUIRED");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);
        var job = await database.JobOpenings.Include(item => item.Skills).Include(item => item.Recruiters)
            .SingleOrDefaultAsync(item => item.JobId == jobId, cancellationToken);
        if (job is null || !job.Recruiters.Any(item => item.EmployeeId == employee.EmployeeId))
        {
            throw Missing();
        }

        CheckVersion(job.RowVersion, expectedVersion);
        var normalizedReason = reasonRequired ? JobRules.NormalizeReason(reason) : null;
        var previous = job.Status;
        var now = Now();
        try
        {
            switch (action)
            {
                case "publish":
                    if (job.Status != JobStatuses.Draft)
                    {
                        throw new JobStateException(job.Status, action);
                    }

                    await EnsurePublishableAsync(job, now, cancellationToken);
                    job.Publish(now);
                    break;
                case "hold":
                    job.Hold();
                    break;
                case "resume":
                    if (job.Status != JobStatuses.OnHold)
                    {
                        throw new JobStateException(job.Status, action);
                    }

                    await EnsurePublishableAsync(job, now, cancellationToken);
                    job.Resume(now);
                    break;
                case "close":
                    job.Close();
                    break;
                case "cancel":
                    job.Cancel();
                    await EnsureNoLiveCommitmentsAsync(job, cancellationToken);
                    break;
                default:
                    throw new InvalidOperationException($"Unsupported job action '{action}'.");
            }
        }
        catch (JobStateException exception)
        {
            throw TransitionConflict(exception);
        }

        job.UpdatedBy = actor.UserId;
        var auditAction = action switch
        {
            "publish" => "JobPublished",
            "hold" => "JobHeld",
            "resume" => "JobResumed",
            "close" => "JobClosed",
            "cancel" => "JobCancelled",
            _ => throw new InvalidOperationException($"Unsupported job action '{action}'."),
        };
        await audit.WriteAsync(new AuditLogEntry(actor.UserId, ObjectType, job.JobId.ToString(),
            auditAction, previous, job.Status, normalizedReason is null ? null : "ReasonProvided", traceId),
            cancellationToken);
        try
        {
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new PreconditionFailedAppException("Use the current job ETag.");
        }

        var payload = JsonSerializer.Serialize(new
        {
            jobId = job.JobId,
            jobNo = job.JobNo,
            slug = job.Slug,
            status = job.Status,
        });
        await outbox.EnqueueAsync(new OutboxEnvelope(
            $"job-{job.JobId}-{action}-{Convert.ToBase64String(job.RowVersion)}",
            auditAction,
            job.JobId.ToString(),
            payload), cancellationToken);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return await LoadResultAsync(jobId, actor, cancellationToken);
    }

    private async Task EnsurePublishableAsync(JobOpening job, DateTime now, CancellationToken cancellationToken)
    {
        var requisition = await LockAndLoadRequisitionAsync(job.RequisitionId, cancellationToken)
            ?? throw new NotFoundAppException("Requisition was not found.", "REQUISITION_NOT_FOUND");
        if (requisition.Status != RequisitionStatuses.Approved)
        {
            throw new ConflictAppException(
                "A job can only be published or resumed against an approved requisition.",
                "JOB_REQUISITION_NOT_APPROVED");
        }

        var allocated = await SumAllocatedAsync(job.RequisitionId, null, cancellationToken);
        if (allocated > requisition.VacancyCount)
        {
            throw new ConflictAppException(
                "Total job allocations exceed the approved requisition vacancy count.",
                "JOB_ALLOCATION_EXCEEDED");
        }

        if (AsUtc(job.DeadlineUtc) <= now)
        {
            throw new ConflictAppException(
                "A job cannot be published or resumed after its application deadline.",
                "JOB_DEADLINE_EXPIRED");
        }

        if (!await ActiveRecruiterExistsAsync(job.JobId, cancellationToken))
        {
            throw new ConflictAppException(
                "Assign at least one active recruiter before publishing or resuming a job.",
                "JOB_RECRUITER_REQUIRED");
        }
    }

    /// <summary>
    /// BR-02: cancellation is blocked while live applications, offers or hires exist. Rejected,
    /// Withdrawn and NotJoined applications no longer block cancellation; a Joined hire still does.
    /// Offer obligations are added to this guard with the offers slice (Week 11).
    /// </summary>
    private async Task EnsureNoLiveCommitmentsAsync(JobOpening job, CancellationToken cancellationToken)
    {
        var hasLiveApplications = await database.JobApplications.AsNoTracking()
            .AnyAsync(application => application.JobId == job.JobId
                && application.Status != ApplicationStatuses.Rejected
                && application.Status != ApplicationStatuses.Withdrawn
                && application.Status != ApplicationStatuses.NotJoined, cancellationToken);
        if (hasLiveApplications)
        {
            throw new ConflictAppException(
                "A job with live applications or hires cannot be cancelled.",
                "JOB_HAS_LIVE_COMMITMENTS");
        }
    }

    private async Task<JobResult> LoadResultAsync(long jobId, JobActor actor, CancellationToken cancellationToken)
    {
        var row = await (from job in database.JobOpenings.AsNoTracking()
            join requisition in database.HiringRequisitions.AsNoTracking()
                on job.RequisitionId equals requisition.RequisitionId
            join location in database.Set<Location>().AsNoTracking() on job.LocationId equals location.LocationId
            join workMode in database.Set<WorkMode>().AsNoTracking() on job.WorkModeId equals workMode.WorkModeId
            join department in database.Set<Department>().AsNoTracking()
                on requisition.DepartmentId equals department.DepartmentId
            join designation in database.Set<Designation>().AsNoTracking()
                on requisition.DesignationId equals designation.DesignationId
            join employmentType in database.Set<EmploymentType>().AsNoTracking()
                on requisition.EmploymentTypeId equals employmentType.EmploymentTypeId
            where job.JobId == jobId
            select new DetailRow(
                job.JobId,
                job.JobNo,
                job.RequisitionId,
                requisition.RequestNo,
                requisition.Status,
                department.Name,
                designation.Name,
                employmentType.Name,
                requisition.MinExperienceMonths,
                requisition.MaxExperienceMonths,
                job.Title,
                job.Slug,
                job.Description,
                job.Status,
                job.LocationId,
                location.Name,
                job.WorkModeId,
                workMode.Name,
                job.AllocatedVacancies,
                job.DeadlineUtc,
                job.PublishedAtUtc,
                job.CreatedAtUtc,
                job.UpdatedAtUtc,
                job.RowVersion)).SingleOrDefaultAsync(cancellationToken) ?? throw Missing();

        var skills = await database.JobSkills.AsNoTracking()
            .Where(skill => skill.JobId == jobId)
            .Join(database.Set<Skill>().AsNoTracking(), skill => skill.SkillId, master => master.SkillId,
                (skill, master) => new { master.SkillId, master.Name, skill.Required })
            .OrderBy(skill => skill.SkillId)
            .Select(skill => new JobSkillView(skill.SkillId, skill.Name, skill.Required))
            .ToArrayAsync(cancellationToken);

        var recruiters = await database.JobRecruiters.AsNoTracking()
            .Where(item => item.JobId == jobId)
            .Join(database.Set<EmployeeProfile>().AsNoTracking(), item => item.EmployeeId,
                employee => employee.EmployeeId,
                (item, employee) => new { employee.EmployeeId, employee.FullName })
            .OrderBy(item => item.EmployeeId)
            .Select(item => new JobRecruiterView(item.EmployeeId, item.FullName))
            .ToArrayAsync(cancellationToken);

        var actorEmployee = await FindActorEmployeeAsync(actor.UserId, cancellationToken);
        var assigned = actorEmployee is not null
            && recruiters.Any(item => item.EmployeeId == actorEmployee.EmployeeId);
        var actions = ActionsFor(row.Status, actor, assigned);
        var detail = new JobDetail(
            row.JobId, row.JobNo, row.RequisitionId, row.RequestNo, row.RequisitionStatus, row.DepartmentName,
            row.DesignationName, row.EmploymentTypeName, row.MinExperienceMonths, row.MaxExperienceMonths,
            row.Title, row.Slug, row.Description, row.Status, row.LocationId, row.LocationName, row.WorkModeId,
            row.WorkModeName, row.AllocatedVacancies, AsUtc(row.DeadlineUtc), AsUtc(row.PublishedAtUtc),
            AsUtc(row.CreatedAtUtc), AsUtc(row.UpdatedAtUtc), skills, recruiters, actions);
        return new(detail, row.RowVersion);
    }

    private async Task ValidateActiveMastersAsync(JobContent content, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var locationActive = await database.Set<Location>().AsNoTracking()
            .Where(location => location.LocationId == content.LocationId)
            .Select(location => (bool?)location.IsActive).SingleOrDefaultAsync(cancellationToken);
        if (locationActive != true)
        {
            errors["locationId"] = ["Select an active location."];
        }

        var workModeActive = await database.Set<WorkMode>().AsNoTracking()
            .Where(workMode => workMode.WorkModeId == content.WorkModeId)
            .Select(workMode => (bool?)workMode.IsActive).SingleOrDefaultAsync(cancellationToken);
        if (workModeActive != true)
        {
            errors["workModeId"] = ["Select an active work mode."];
        }

        var skillIds = content.SkillIds;
        var activeSkills = await database.Set<Skill>().AsNoTracking()
            .Where(skill => skillIds.Contains(skill.SkillId) && skill.IsActive)
            .Select(skill => skill.SkillId).ToArrayAsync(cancellationToken);
        if (activeSkills.Length != skillIds.Count)
        {
            errors["skillIds"] = ["One or more selected skills are invalid or inactive."];
        }

        var recruiterIds = content.RecruiterIds;
        var activeRecruiters = await (from employee in database.Set<EmployeeProfile>().AsNoTracking()
            join user in database.Users.AsNoTracking() on employee.UserId equals user.Id
            join userRole in database.UserRoles.AsNoTracking() on employee.UserId equals userRole.UserId
            join role in database.Roles.AsNoTracking() on userRole.RoleId equals role.Id
            where recruiterIds.Contains(employee.EmployeeId) && user.IsActive && role.Name == AppRoles.Recruiter
            select employee.EmployeeId).Distinct().ToArrayAsync(cancellationToken);
        if (activeRecruiters.Length != recruiterIds.Count)
        {
            errors["recruiterIds"] = ["One or more assigned recruiters are invalid or inactive."];
        }

        if (errors.Count > 0)
        {
            throw new ValidationAppException("One or more selected master values are invalid or inactive.",
                errors, "JOB_INVALID");
        }
    }

    private Task<bool> ActiveRecruiterExistsAsync(long jobId, CancellationToken cancellationToken) =>
        (from item in database.JobRecruiters.AsNoTracking()
            join employee in database.Set<EmployeeProfile>().AsNoTracking()
                on item.EmployeeId equals employee.EmployeeId
            join user in database.Users.AsNoTracking() on employee.UserId equals user.Id
            join userRole in database.UserRoles.AsNoTracking() on employee.UserId equals userRole.UserId
            join role in database.Roles.AsNoTracking() on userRole.RoleId equals role.Id
            where item.JobId == jobId && user.IsActive && role.Name == AppRoles.Recruiter
            select item.EmployeeId).AnyAsync(cancellationToken);

    private async Task<string> NextJobNoAsync(int year, CancellationToken cancellationToken)
    {
        var prefix = $"JOB-{year}-";
        var last = await database.JobOpenings.AsNoTracking()
            .Where(job => job.JobNo.StartsWith(prefix))
            .OrderByDescending(job => job.JobNo.Length)
            .ThenByDescending(job => job.JobNo)
            .Select(job => job.JobNo).FirstOrDefaultAsync(cancellationToken);
        var next = 1;
        if (last is not null && int.TryParse(last[prefix.Length..], out var parsed) && parsed > 0)
        {
            next = parsed + 1;
        }

        return $"{prefix}{next:D4}";
    }

    private async Task<HiringRequisition?> LockAndLoadRequisitionAsync(long requisitionId,
        CancellationToken cancellationToken)
    {
        // Acquire an update lock on the requisition row for the rest of the transaction so
        // concurrent job allocations serialize and the approved vacancy cap cannot be exceeded.
        await database.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT [RequisitionId] FROM [HiringRequisitions] WITH (UPDLOCK, HOLDLOCK) WHERE [RequisitionId] = {requisitionId}",
            cancellationToken);
        return await database.HiringRequisitions.AsNoTracking()
            .SingleOrDefaultAsync(requisition => requisition.RequisitionId == requisitionId, cancellationToken);
    }

    private async Task<int> SumAllocatedAsync(long requisitionId, long? excludeJobId,
        CancellationToken cancellationToken)
    {
        var rows = database.JobOpenings.AsNoTracking()
            .Where(job => job.RequisitionId == requisitionId && job.Status != JobStatuses.Cancelled);
        if (excludeJobId is long excluded)
        {
            rows = rows.Where(job => job.JobId != excluded);
        }

        return await rows.SumAsync(job => (int?)job.AllocatedVacancies, cancellationToken) ?? 0;
    }

    private async Task<JobScope> ResolveScopeAsync(JobActor actor, CancellationToken cancellationToken)
    {
        if (actor.Permissions.Contains(PermissionCodes.RequisitionApprove))
        {
            return new JobScope(true, null, null);
        }

        if (actor.Permissions.Contains(PermissionCodes.JobManage))
        {
            var employee = await FindActorEmployeeAsync(actor.UserId, cancellationToken)
                ?? throw new ForbiddenAppException("An employee profile is required to access jobs.",
                    "JOB_SCOPE_REQUIRED");
            return new JobScope(false, null, employee.EmployeeId);
        }

        if (actor.Permissions.Contains(PermissionCodes.RequisitionCreate))
        {
            var employee = await FindActorEmployeeAsync(actor.UserId, cancellationToken)
                ?? throw new ForbiddenAppException("An employee profile with a department is required to read jobs.",
                    "JOB_SCOPE_REQUIRED");
            return new JobScope(false, employee.DepartmentId, null);
        }

        return new JobScope(true, null, null);
    }

    private IQueryable<JobOpening> ApplyScope(IQueryable<JobOpening> rows, JobScope scope)
    {
        if (scope.DepartmentId is long departmentId)
        {
            rows = rows.Where(job => database.HiringRequisitions.Any(requisition =>
                requisition.RequisitionId == job.RequisitionId && requisition.DepartmentId == departmentId));
        }

        if (scope.EmployeeId is long employeeId)
        {
            rows = rows.Where(job => database.JobRecruiters.Any(item =>
                item.JobId == job.JobId && item.EmployeeId == employeeId));
        }

        return rows;
    }

    private Task<EmployeeSnapshot?> FindActorEmployeeAsync(Guid userId, CancellationToken cancellationToken) =>
        database.Set<EmployeeProfile>().AsNoTracking()
            .Where(employee => employee.UserId == userId)
            .Select(employee => new EmployeeSnapshot(employee.EmployeeId, employee.DepartmentId, employee.FullName))
            .SingleOrDefaultAsync(cancellationToken);

    private static JobActions ActionsFor(string status, JobActor actor, bool assigned)
    {
        var canManage = actor.Permissions.Contains(PermissionCodes.JobManage) && assigned;
        return new JobActions(
            CanEdit: canManage && JobStatuses.IsEditable(status),
            CanPublish: canManage && status == JobStatuses.Draft,
            CanHold: canManage && status == JobStatuses.Published,
            CanResume: canManage && status == JobStatuses.OnHold,
            CanClose: canManage && status is JobStatuses.Published or JobStatuses.OnHold,
            CanCancel: canManage && status is JobStatuses.Draft or JobStatuses.Published or JobStatuses.OnHold);
    }

    private static void RequireRead(JobActor actor)
    {
        if (!actor.Permissions.Contains(PermissionCodes.JobRead)
            && !actor.Permissions.Contains(PermissionCodes.JobManage))
        {
            throw new ForbiddenAppException("You do not have permission to perform this action.", "FORBIDDEN");
        }
    }

    private static void Require(JobActor actor, string permission)
    {
        if (!actor.Permissions.Contains(permission))
        {
            throw new ForbiddenAppException("You do not have permission to perform this action.", "FORBIDDEN");
        }
    }

    private static void CheckVersion(byte[] current, byte[] expected)
    {
        if (expected is null || !current.AsSpan().SequenceEqual(expected))
        {
            throw new PreconditionFailedAppException("Use the current job ETag.");
        }
    }

    private static void ValidatePage(int page, int pageSize)
    {
        if (page < 1)
        {
            throw Invalid("page", "Page must be at least 1.");
        }

        if (pageSize is < 1 or > 100)
        {
            throw Invalid("pageSize", "Page size must be between 1 and 100.");
        }
    }

    private static ConflictAppException TransitionConflict(JobStateException exception) =>
        new($"Job cannot '{exception.Action}' from state '{exception.FromState}'.",
            "INVALID_JOB_TRANSITION");

    private static ValidationAppException Invalid(string field, string message) =>
        new("One or more query parameters are invalid.",
            new Dictionary<string, string[]> { [field] = [message] }, "VALIDATION_FAILED");

    private static NotFoundAppException Missing() =>
        new("Job was not found.", "JOB_NOT_FOUND");

    private DateTime Now() => timeProvider.GetUtcNow().UtcDateTime;

    private static DateTime AsUtc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static DateTime? AsUtc(DateTime? value) => value.HasValue ? AsUtc(value.Value) : null;

    private sealed record EmployeeSnapshot(long EmployeeId, long DepartmentId, string FullName);

    private sealed record JobScope(bool All, long? DepartmentId, long? EmployeeId);

    private sealed record SummaryRow(
        long JobId,
        string JobNo,
        long RequisitionId,
        string? RequestNo,
        string Title,
        string Slug,
        string Status,
        long LocationId,
        string? LocationName,
        long WorkModeId,
        string? WorkModeName,
        int AllocatedVacancies,
        DateTime DeadlineUtc,
        DateTime? PublishedAtUtc,
        DateTime CreatedAtUtc,
        DateTime? UpdatedAtUtc);

    private sealed record DetailRow(
        long JobId,
        string JobNo,
        long RequisitionId,
        string RequestNo,
        string RequisitionStatus,
        string DepartmentName,
        string DesignationName,
        string EmploymentTypeName,
        int MinExperienceMonths,
        int MaxExperienceMonths,
        string Title,
        string Slug,
        string Description,
        string Status,
        long LocationId,
        string LocationName,
        long WorkModeId,
        string WorkModeName,
        int AllocatedVacancies,
        DateTime DeadlineUtc,
        DateTime? PublishedAtUtc,
        DateTime CreatedAtUtc,
        DateTime? UpdatedAtUtc,
        byte[] RowVersion);
}
