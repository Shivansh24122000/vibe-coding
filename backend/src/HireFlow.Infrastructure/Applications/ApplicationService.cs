using System.Data;
using System.Text.Json;
using HireFlow.Application.Admin;
using HireFlow.Application.Applications;
using HireFlow.Application.Authorization;
using HireFlow.Application.Common.Exceptions;
using HireFlow.Application.Common.Interfaces;
using HireFlow.Application.Common.Models;
using HireFlow.Application.Jobs;
using HireFlow.Domain.Applications;
using HireFlow.Domain.Candidates;
using HireFlow.Domain.Jobs;
using HireFlow.Domain.Organization;
using HireFlow.Domain.Requisitions;
using HireFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace HireFlow.Infrastructure.Applications;

/// <summary>
/// Implements FR-07/FR-08 and BR-03: apply with immutable snapshots, scoped pipeline reads,
/// screening/shortlisting/rejection/selection/withdrawal with ETag preconditions, confidential
/// internal notes and public-safe candidate projections. Every state change writes history, audit
/// and a minimal outbox event in the same transaction.
/// </summary>
internal sealed class ApplicationService(
    HireFlowDbContext database,
    IAuditLogWriter audit,
    IOutboxWriter outbox,
    TimeProvider timeProvider) : IApplicationService
{
    private const string ObjectType = "JobApplication";

    public async Task<ApplicationCreated> ApplyAsync(long jobId, ApplyCommand command, ApplicationActor actor,
        string traceId, CancellationToken cancellationToken = default)
    {
        Require(actor, PermissionCodes.ApplicationApply);
        var normalized = ApplicationRules.NormalizeApply(command);
        var candidate = await LoadVerifiedCandidateAsync(actor.UserId, cancellationToken)
            ?? throw new ForbiddenAppException(
                "A verified candidate profile is required to apply.", "CANDIDATE_NOT_VERIFIED");
        var source = normalized.Source!;
        var now = Now();

        await using var transaction = await database.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);
        try
        {
            // Serialize applications for the same job so duplicate detection and eligibility checks
            // see a stable job state; the unique index on (JobId, CandidateId) remains the final guard.
            await database.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT [JobId] FROM [JobOpenings] WITH (UPDLOCK, HOLDLOCK) WHERE [JobId] = {jobId}",
                cancellationToken);
            var job = await (from opening in database.JobOpenings.AsNoTracking()
                join requisition in database.HiringRequisitions.AsNoTracking()
                    on opening.RequisitionId equals requisition.RequisitionId
                where opening.JobId == jobId
                select new JobForApply(
                    opening.JobId, opening.Status, opening.DeadlineUtc, opening.Title, opening.Description,
                    opening.LocationId, opening.WorkModeId, requisition.MinExperienceMonths,
                    requisition.MaxExperienceMonths)).SingleOrDefaultAsync(cancellationToken);
            if (job is null || job.Status != JobStatuses.Published || AsUtc(job.DeadlineUtc) <= now)
            {
                throw new NotFoundAppException(
                    "Job was not found or is not accepting applications.", "JOB_NOT_FOUND");
            }

            if (await database.JobApplications.AsNoTracking().AnyAsync(
                application => application.JobId == jobId && application.CandidateId == candidate.CandidateId,
                cancellationToken))
            {
                throw Duplicate();
            }

            var document = await database.CandidateDocuments.AsNoTracking().SingleOrDefaultAsync(
                item => item.DocumentId == normalized.ResumeDocumentId && item.CandidateId == candidate.CandidateId,
                cancellationToken);
            if (document is null)
            {
                throw new NotFoundAppException("Document was not found.", "DOCUMENT_NOT_FOUND");
            }

            if (document.ScanStatus != CandidateDocumentScanStatuses.Ready)
            {
                throw new ConflictAppException(
                    "Only a ready resume can be attached to an application.", "APPLICATION_RESUME_NOT_READY");
            }

            var locationName = await database.Set<Location>().AsNoTracking()
                .Where(location => location.LocationId == job.LocationId)
                .Select(location => location.Name).SingleOrDefaultAsync(cancellationToken) ?? string.Empty;
            var workModeName = await database.Set<WorkMode>().AsNoTracking()
                .Where(workMode => workMode.WorkModeId == job.WorkModeId)
                .Select(workMode => workMode.Name).SingleOrDefaultAsync(cancellationToken) ?? string.Empty;
            var skills = await database.JobSkills.AsNoTracking()
                .Where(skill => skill.JobId == jobId)
                .Join(database.Set<Skill>().AsNoTracking(), skill => skill.SkillId, master => master.SkillId,
                    (skill, master) => new { master.SkillId, master.Name, skill.Required })
                .OrderBy(item => item.SkillId)
                .ToArrayAsync(cancellationToken);
            var requirementsJson = JobRules.CreateRequirementsSnapshot(
                job.Title, job.Description, job.LocationId, locationName, job.WorkModeId, workModeName,
                job.MinExperienceMonths, job.MaxExperienceMonths,
                skills.Select(item => new JobSkillSnapshotItem(item.SkillId, item.Name, item.Required)));
            var profileJson = ApplicationRules.CreateProfileSnapshot(candidate.Snapshot);

            // Application numbers are sequential per year; the transaction-scoped app lock keeps
            // concurrent submissions to different jobs from colliding on the unique ApplicationNo.
            var lockResult = await AcquireSequenceLockAsync(cancellationToken);
            if (lockResult < 0)
            {
                throw new ConflictAppException(
                    "The application service is busy. Try again.", "APPLICATION_BUSY");
            }

            var application = new JobApplication
            {
                JobId = jobId,
                CandidateId = candidate.CandidateId,
                ResumeDocumentId = document.DocumentId,
                ApplicationNo = await NextApplicationNoAsync(now.Year, cancellationToken),
                ProfileSnapshotJson = profileJson,
                Source = source,
                JobRequirementsSnapshotJson = requirementsJson,
                AppliedAtUtc = now,
                Status = ApplicationStatuses.Applied,
                CreatedBy = actor.UserId,
            };
            database.JobApplications.Add(application);
            await database.SaveChangesAsync(cancellationToken);

            database.ApplicationStatusHistories.Add(new ApplicationStatusHistory
            {
                ApplicationId = application.ApplicationId,
                FromStatus = null,
                ToStatus = ApplicationStatuses.Applied,
                ActorUserId = actor.UserId,
                Reason = null,
                OccurredAtUtc = now,
            });
            await audit.WriteAsync(new AuditLogEntry(actor.UserId, ObjectType,
                application.ApplicationId.ToString(), "ApplicationSubmitted", null,
                ApplicationStatuses.Applied, null, traceId), cancellationToken);
            await database.SaveChangesAsync(cancellationToken);

            await outbox.EnqueueAsync(new OutboxEnvelope(
                $"application-{application.ApplicationId}-submitted-{Convert.ToBase64String(application.RowVersion)}",
                "ApplicationSubmitted",
                application.ApplicationId.ToString(),
                JsonSerializer.Serialize(new
                {
                    applicationId = application.ApplicationId,
                    applicationNo = application.ApplicationNo,
                    jobId,
                    status = application.Status,
                })), cancellationToken);
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return new ApplicationCreated(application.ApplicationId, application.ApplicationNo, jobId,
                application.Status, AsUtc(application.AppliedAtUtc));
        }
        catch (DbUpdateException exception) when (
            exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            await transaction.RollbackAsync(cancellationToken);
            database.ChangeTracker.Clear();
            throw Duplicate();
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(cancellationToken);
            database.ChangeTracker.Clear();
            throw new PreconditionFailedAppException("Use the current application ETag.");
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    public async Task<PagedResult<ApplicationSummary>> ListAsync(ApplicationQuery query, ApplicationActor actor,
        CancellationToken cancellationToken = default)
    {
        Require(actor, PermissionCodes.ApplicationRead);
        ValidatePage(query.Page, query.PageSize);
        ApplicationRules.ValidateListSort(query.Sort, query.Direction);
        var scope = await ResolveStaffScopeAsync(actor, cancellationToken);
        if (scope.Kind is StaffScopeKind.Panel or StaffScopeKind.None)
        {
            throw new ForbiddenAppException("You do not have access to the application pipeline.", "FORBIDDEN");
        }

        var rows = ApplyScope(database.JobApplications.AsNoTracking(), scope);

        if (query.JobId is long jobId)
        {
            if (jobId <= 0)
            {
                throw Invalid("jobId", "Select a valid job.");
            }

            rows = rows.Where(application => application.JobId == jobId);
        }

        var status = query.Status?.Trim();
        if (!string.IsNullOrEmpty(status))
        {
            if (!ApplicationStatuses.All.Contains(status, StringComparer.Ordinal))
            {
                throw Invalid("status", "Use a canonical application status.");
            }

            rows = rows.Where(application => application.Status == status);
        }

        var search = query.Search?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            if (search.Length > 150)
            {
                throw Invalid("search", "Search must be 150 characters or fewer.");
            }

            rows = rows.Where(application => application.ApplicationNo.Contains(search)
                || database.Set<CandidateProfile>().Any(candidate =>
                    candidate.CandidateId == application.CandidateId && candidate.FullName.Contains(search))
                || database.JobOpenings.Any(job =>
                    job.JobId == application.JobId && job.Title.Contains(search)));
        }

        var sort = string.IsNullOrWhiteSpace(query.Sort) ? "appliedAtUtc" : query.Sort;
        var descending = (string.IsNullOrWhiteSpace(query.Direction) ? "desc" : query.Direction) == "desc";
        var ordered = (sort switch
        {
            "applicationNo" => descending
                ? rows.OrderByDescending(application => application.ApplicationNo)
                : rows.OrderBy(application => application.ApplicationNo),
            "status" => descending
                ? rows.OrderByDescending(application => application.Status)
                : rows.OrderBy(application => application.Status),
            "updatedAtUtc" => descending
                ? rows.OrderByDescending(application => application.UpdatedAtUtc)
                : rows.OrderBy(application => application.UpdatedAtUtc),
            _ => descending
                ? rows.OrderByDescending(application => application.AppliedAtUtc)
                : rows.OrderBy(application => application.AppliedAtUtc),
        }).ThenBy(application => application.ApplicationId);

        var total = await rows.CountAsync(cancellationToken);
        var offset = ((long)query.Page - 1) * query.PageSize;
        if (offset >= total)
        {
            return new([], query.Page, query.PageSize, total, (int)Math.Ceiling((double)total / query.PageSize));
        }

        var page = await ordered.Skip((int)offset).Take(query.PageSize).Select(application => new SummaryRow(
            application.ApplicationId,
            application.ApplicationNo,
            application.JobId,
            database.JobOpenings.Where(job => job.JobId == application.JobId)
                .Select(job => job.JobNo).FirstOrDefault(),
            database.JobOpenings.Where(job => job.JobId == application.JobId)
                .Select(job => job.Title).FirstOrDefault(),
            application.CandidateId,
            database.Set<CandidateProfile>().Where(candidate => candidate.CandidateId == application.CandidateId)
                .Select(candidate => candidate.FullName).FirstOrDefault(),
            application.Status,
            application.AppliedAtUtc,
            application.UpdatedAtUtc)).ToArrayAsync(cancellationToken);

        var items = page.Select(row => new ApplicationSummary(
            row.ApplicationId, row.ApplicationNo, row.JobId, row.JobNo ?? string.Empty,
            row.JobTitle ?? string.Empty, row.CandidateId, row.CandidateName ?? string.Empty, row.Status,
            AsUtc(row.AppliedAtUtc), AsUtc(row.UpdatedAtUtc))).ToArray();
        return new(items, query.Page, query.PageSize, total, (int)Math.Ceiling((double)total / query.PageSize));
    }

    public async Task<PagedResult<CandidateApplicationSummary>> ListMineAsync(CandidateApplicationQuery query,
        ApplicationActor actor, CancellationToken cancellationToken = default)
    {
        Require(actor, PermissionCodes.ApplicationApply);
        ValidatePage(query.Page, query.PageSize);
        ApplicationRules.ValidateCandidateSort(query.Sort, query.Direction);
        var candidateId = await ResolveCandidateIdAsync(actor.UserId, cancellationToken);
        var rows = database.JobApplications.AsNoTracking()
            .Where(application => application.CandidateId == candidateId);

        var sort = string.IsNullOrWhiteSpace(query.Sort) ? "appliedAtUtc" : query.Sort;
        var descending = (string.IsNullOrWhiteSpace(query.Direction) ? "desc" : query.Direction) == "desc";
        var ordered = (sort switch
        {
            "applicationNo" => descending
                ? rows.OrderByDescending(application => application.ApplicationNo)
                : rows.OrderBy(application => application.ApplicationNo),
            _ => descending
                ? rows.OrderByDescending(application => application.AppliedAtUtc)
                : rows.OrderBy(application => application.AppliedAtUtc),
        }).ThenBy(application => application.ApplicationId);

        var total = await rows.CountAsync(cancellationToken);
        var offset = ((long)query.Page - 1) * query.PageSize;
        if (offset >= total)
        {
            return new([], query.Page, query.PageSize, total, (int)Math.Ceiling((double)total / query.PageSize));
        }

        var page = await ordered.Skip((int)offset).Take(query.PageSize).Select(application => new CandidateSummaryRow(
            application.ApplicationId,
            application.ApplicationNo,
            application.JobId,
            database.JobOpenings.Where(job => job.JobId == application.JobId)
                .Select(job => job.Title).FirstOrDefault(),
            database.JobOpenings.Where(job => job.JobId == application.JobId)
                .Select(job => job.Slug).FirstOrDefault(),
            application.Status,
            application.AppliedAtUtc)).ToArrayAsync(cancellationToken);

        var items = page.Select(row => new CandidateApplicationSummary(
            row.ApplicationId, row.ApplicationNo, row.JobId, row.JobTitle ?? string.Empty,
            row.JobSlug ?? string.Empty, ApplicationStatuses.ToCandidateStatus(row.Status),
            AsUtc(row.AppliedAtUtc), ApplicationStatuses.CanWithdraw(row.Status))).ToArray();
        return new(items, query.Page, query.PageSize, total, (int)Math.Ceiling((double)total / query.PageSize));
    }

    public async Task<ApplicationDetailResult> GetAsync(long applicationId, ApplicationActor actor,
        CancellationToken cancellationToken = default)
    {
        if (actor.Permissions.Contains(PermissionCodes.ApplicationRead))
        {
            return await LoadStaffDetailAsync(applicationId, actor, cancellationToken);
        }

        if (!actor.Permissions.Contains(PermissionCodes.ApplicationApply))
        {
            throw new ForbiddenAppException("You do not have access to this resource.", "FORBIDDEN");
        }

        var candidateId = await TryResolveCandidateIdAsync(actor.UserId, cancellationToken);
        if (candidateId is null)
        {
            throw new ForbiddenAppException("You do not have access to this resource.", "FORBIDDEN");
        }

        return await LoadCandidateDetailAsync(applicationId, candidateId.Value, cancellationToken);
    }

    public Task<ApplicationDetailResult> ScreenAsync(long applicationId, byte[] expectedVersion,
        ApplicationActor actor, string traceId, CancellationToken cancellationToken = default) =>
        TransitionAsync(applicationId, "screen", null, expectedVersion, actor, traceId, cancellationToken);

    public Task<ApplicationDetailResult> ShortlistAsync(long applicationId, string? reason,
        byte[] expectedVersion, ApplicationActor actor, string traceId, CancellationToken cancellationToken = default) =>
        TransitionAsync(applicationId, "shortlist", reason, expectedVersion, actor, traceId, cancellationToken);

    public Task<ApplicationDetailResult> RejectAsync(long applicationId, string reason,
        byte[] expectedVersion, ApplicationActor actor, string traceId, CancellationToken cancellationToken = default) =>
        TransitionAsync(applicationId, "reject", reason, expectedVersion, actor, traceId, cancellationToken);

    public Task<ApplicationDetailResult> SelectAsync(long applicationId, string reason,
        byte[] expectedVersion, ApplicationActor actor, string traceId, CancellationToken cancellationToken = default) =>
        TransitionAsync(applicationId, "select", reason, expectedVersion, actor, traceId, cancellationToken);

    public async Task<ApplicationDetailResult> WithdrawAsync(long applicationId, string? reason,
        byte[] expectedVersion, ApplicationActor actor, string traceId, CancellationToken cancellationToken = default)
    {
        Require(actor, PermissionCodes.ApplicationApply);
        var normalizedReason = ApplicationRules.NormalizeOptionalReason(reason);
        var candidateId = await TryResolveCandidateIdAsync(actor.UserId, cancellationToken)
            ?? throw new ForbiddenAppException(
                "A candidate profile is required to withdraw an application.", "CANDIDATE_NOT_VERIFIED");

        await using var transaction = await database.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);
        try
        {
            var application = await LockApplicationAsync(applicationId, cancellationToken) ?? throw Missing();
            if (application.CandidateId != candidateId)
            {
                throw Missing();
            }

            CheckVersion(application.RowVersion, expectedVersion);
            var previous = application.Status;
            var now = Now();
            try
            {
                application.Withdraw();
            }
            catch (ApplicationStateException)
            {
                throw new ConflictAppException(
                    "Application can no longer be withdrawn.", "INVALID_APPLICATION_TRANSITION");
            }

            application.UpdatedBy = actor.UserId;
            database.ApplicationStatusHistories.Add(new ApplicationStatusHistory
            {
                ApplicationId = application.ApplicationId,
                FromStatus = previous,
                ToStatus = application.Status,
                ActorUserId = actor.UserId,
                Reason = normalizedReason,
                OccurredAtUtc = now,
            });
            await ReleaseOpenOffersAsync(application, now, cancellationToken);
            await CancelScheduledInterviewsAsync(application, now, cancellationToken);
            await audit.WriteAsync(new AuditLogEntry(actor.UserId, ObjectType,
                application.ApplicationId.ToString(), "ApplicationWithdrawn", previous, application.Status,
                normalizedReason is null ? null : "ReasonProvided", traceId), cancellationToken);
            await database.SaveChangesAsync(cancellationToken);

            await outbox.EnqueueAsync(new OutboxEnvelope(
                $"application-{application.ApplicationId}-withdrawn-{Convert.ToBase64String(application.RowVersion)}",
                "ApplicationWithdrawn",
                application.ApplicationId.ToString(),
                MinimalPayload(application)), cancellationToken);
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(cancellationToken);
            database.ChangeTracker.Clear();
            throw new PreconditionFailedAppException("Use the current application ETag.");
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }

        return await LoadCandidateDetailAsync(applicationId, candidateId, cancellationToken);
    }

    public async Task<ApplicationNoteView> AddNoteAsync(long applicationId, string body,
        ApplicationActor actor, string traceId, CancellationToken cancellationToken = default)
    {
        Require(actor, PermissionCodes.ApplicationScreen);
        var normalizedBody = ApplicationRules.NormalizeNoteBody(body);
        var jobId = await database.JobApplications.AsNoTracking()
            .Where(application => application.ApplicationId == applicationId)
            .Select(application => (long?)application.JobId)
            .SingleOrDefaultAsync(cancellationToken) ?? throw Missing();
        if (!await IsAssignedRecruiterAsync(actor.UserId, jobId, cancellationToken))
        {
            throw Missing();
        }

        var now = Now();
        var note = new ApplicationNote
        {
            ApplicationId = applicationId,
            AuthorUserId = actor.UserId,
            Body = normalizedBody,
            CreatedAtUtc = now,
        };
        database.ApplicationNotes.Add(note);
        await audit.WriteAsync(new AuditLogEntry(actor.UserId, ObjectType, applicationId.ToString(),
            "ApplicationNoteAdded", null, null, null, traceId), cancellationToken);
        await database.SaveChangesAsync(cancellationToken);
        var authorName = await database.Set<EmployeeProfile>().AsNoTracking()
            .Where(employee => employee.UserId == actor.UserId)
            .Select(employee => employee.FullName).SingleOrDefaultAsync(cancellationToken) ?? "Staff";
        return new ApplicationNoteView(note.NoteId, note.ApplicationId, note.AuthorUserId, authorName,
            note.Body, AsUtc(note.CreatedAtUtc));
    }

    public async Task<IReadOnlyList<ApplicationNoteView>> ListNotesAsync(long applicationId,
        ApplicationActor actor, CancellationToken cancellationToken = default)
    {
        Require(actor, PermissionCodes.ApplicationRead);
        var scope = await ResolveStaffScopeAsync(actor, cancellationToken);
        if (scope.Kind is StaffScopeKind.Panel or StaffScopeKind.None)
        {
            throw Missing();
        }

        var visible = await ApplyScope(database.JobApplications.AsNoTracking(), scope)
            .AnyAsync(application => application.ApplicationId == applicationId, cancellationToken);
        if (!visible)
        {
            throw Missing();
        }

        var notes = await database.ApplicationNotes.AsNoTracking()
            .Where(note => note.ApplicationId == applicationId)
            .OrderBy(note => note.CreatedAtUtc)
            .ThenBy(note => note.NoteId)
            .ToArrayAsync(cancellationToken);
        var authorIds = notes.Select(note => note.AuthorUserId).Distinct().ToArray();
        var names = await database.Set<EmployeeProfile>().AsNoTracking()
            .Where(employee => authorIds.Contains(employee.UserId))
            .Select(employee => new { employee.UserId, employee.FullName })
            .ToArrayAsync(cancellationToken);
        return notes.Select(note => new ApplicationNoteView(
            note.NoteId,
            note.ApplicationId,
            note.AuthorUserId,
            names.FirstOrDefault(item => item.UserId == note.AuthorUserId)?.FullName ?? "Staff",
            note.Body,
            AsUtc(note.CreatedAtUtc))).ToArray();
    }

    public async Task<ApplicationHistoryResult> GetHistoryAsync(long applicationId, ApplicationActor actor,
        CancellationToken cancellationToken = default)
    {
        if (actor.Permissions.Contains(PermissionCodes.ApplicationRead))
        {
            var scope = await ResolveStaffScopeAsync(actor, cancellationToken);
            var visible = await ApplyScope(database.JobApplications.AsNoTracking(), scope)
                .AnyAsync(application => application.ApplicationId == applicationId, cancellationToken);
            if (!visible)
            {
                throw Missing();
            }

            var history = await database.ApplicationStatusHistories.AsNoTracking()
                .Where(item => item.ApplicationId == applicationId)
                .OrderBy(item => item.OccurredAtUtc)
                .ThenBy(item => item.HistoryId)
                .Select(item => new ApplicationHistoryEntry(
                    item.HistoryId, item.FromStatus, item.ToStatus, item.ActorUserId, item.Reason,
                    item.OccurredAtUtc))
                .ToArrayAsync(cancellationToken);
            return new ApplicationHistoryResult(false,
                history.Select(item => item with { OccurredAtUtc = AsUtc(item.OccurredAtUtc) }).ToArray(), []);
        }

        if (!actor.Permissions.Contains(PermissionCodes.ApplicationApply))
        {
            throw new ForbiddenAppException("You do not have access to this resource.", "FORBIDDEN");
        }

        var candidateId = await TryResolveCandidateIdAsync(actor.UserId, cancellationToken);
        if (candidateId is null)
        {
            throw new ForbiddenAppException("You do not have access to this resource.", "FORBIDDEN");
        }

        var owner = await database.JobApplications.AsNoTracking()
            .AnyAsync(application => application.ApplicationId == applicationId
                && application.CandidateId == candidateId.Value, cancellationToken);
        if (!owner)
        {
            throw Missing();
        }

        var rows = await database.ApplicationStatusHistories.AsNoTracking()
            .Where(item => item.ApplicationId == applicationId)
            .OrderBy(item => item.OccurredAtUtc)
            .ThenBy(item => item.HistoryId)
            .Select(item => new { item.FromStatus, item.ToStatus, item.OccurredAtUtc })
            .ToArrayAsync(cancellationToken);
        var candidateHistory = rows.Select(item => new CandidateApplicationHistoryEntry(
            item.FromStatus is null ? null : ApplicationStatuses.ToCandidateStatus(item.FromStatus),
            ApplicationStatuses.ToCandidateStatus(item.ToStatus),
            AsUtc(item.OccurredAtUtc))).ToArray();
        return new ApplicationHistoryResult(true, [], candidateHistory);
    }

    private async Task<ApplicationDetailResult> TransitionAsync(long applicationId, string action,
        string? reason, byte[] expectedVersion, ApplicationActor actor, string traceId,
        CancellationToken cancellationToken)
    {
        var hasScreen = actor.Permissions.Contains(PermissionCodes.ApplicationScreen);
        var hasSelect = actor.Permissions.Contains(PermissionCodes.ApplicationSelect);
        switch (action)
        {
            case "screen":
            case "shortlist":
                Require(actor, PermissionCodes.ApplicationScreen);
                break;
            case "select":
                Require(actor, PermissionCodes.ApplicationSelect);
                break;
            case "reject":
                if (!hasScreen && !hasSelect)
                {
                    throw new ForbiddenAppException("You do not have permission to perform this action.", "FORBIDDEN");
                }

                break;
        }

        var normalizedReason = action switch
        {
            "shortlist" => ApplicationRules.NormalizeOptionalReason(reason),
            "reject" or "select" => ApplicationRules.NormalizeRequiredReason(reason),
            _ => null,
        };

        await using var transaction = await database.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);
        try
        {
            var application = await LockApplicationAsync(applicationId, cancellationToken) ?? throw Missing();
            var scopeRow = await (from job in database.JobOpenings.AsNoTracking()
                join requisition in database.HiringRequisitions.AsNoTracking()
                    on job.RequisitionId equals requisition.RequisitionId
                where job.JobId == application.JobId
                select new { requisition.DepartmentId }).SingleOrDefaultAsync(cancellationToken);
            if (scopeRow is null)
            {
                throw Missing();
            }

            var employee = await FindEmployeeAsync(actor.UserId, cancellationToken);
            var assignedRecruiter = employee is not null && await database.JobRecruiters.AsNoTracking().AnyAsync(
                item => item.JobId == application.JobId && item.EmployeeId == employee.EmployeeId,
                cancellationToken);
            var departmentManager = employee is not null && employee.DepartmentId == scopeRow.DepartmentId;

            var previous = application.Status;
            var reversingSelection = false;
            switch (action)
            {
                case "screen":
                case "shortlist":
                    if (!assignedRecruiter)
                    {
                        throw Missing();
                    }

                    break;
                case "reject":
                    if (previous == ApplicationStatuses.Selected)
                    {
                        if (!(departmentManager && hasSelect))
                        {
                            if (assignedRecruiter && !hasSelect)
                            {
                                throw new ForbiddenAppException(
                                    "Reversing a selected application requires manager authorization.",
                                    "APPLICATION_MANAGER_REQUIRED");
                            }

                            throw Missing();
                        }

                        reversingSelection = true;
                    }
                    else if (!assignedRecruiter || !hasScreen)
                    {
                        throw Missing();
                    }

                    break;
                case "select":
                    if (!departmentManager)
                    {
                        throw Missing();
                    }

                    break;
            }

            CheckVersion(application.RowVersion, expectedVersion);
            var now = Now();
            try
            {
                switch (action)
                {
                    case "screen":
                        application.StartScreening();
                        break;
                    case "shortlist":
                        application.Shortlist();
                        break;
                    case "reject":
                        application.Reject(reversingSelection);
                        break;
                    case "select":
                        application.Select(now);
                        break;
                    default:
                        throw new InvalidOperationException($"Unsupported application action '{action}'.");
                }
            }
            catch (ApplicationStateException exception)
            {
                throw TransitionConflict(exception);
            }

            application.UpdatedBy = actor.UserId;
            database.ApplicationStatusHistories.Add(new ApplicationStatusHistory
            {
                ApplicationId = application.ApplicationId,
                FromStatus = previous,
                ToStatus = application.Status,
                ActorUserId = actor.UserId,
                Reason = normalizedReason,
                OccurredAtUtc = now,
            });
            if (action == "reject")
            {
                await CancelScheduledInterviewsAsync(application, now, cancellationToken);
            }

            var auditAction = action switch
            {
                "screen" => "ApplicationScreened",
                "shortlist" => "ApplicationShortlisted",
                "reject" => "ApplicationRejected",
                "select" => "ApplicationSelected",
                _ => throw new InvalidOperationException($"Unsupported application action '{action}'."),
            };
            var reasonCode = normalizedReason is null
                ? null
                : action == "reject" && reversingSelection ? "SelectionReversed" : "ReasonProvided";
            await audit.WriteAsync(new AuditLogEntry(actor.UserId, ObjectType,
                application.ApplicationId.ToString(), auditAction, previous, application.Status,
                reasonCode, traceId), cancellationToken);
            await database.SaveChangesAsync(cancellationToken);

            await outbox.EnqueueAsync(new OutboxEnvelope(
                $"application-{application.ApplicationId}-{action}-{Convert.ToBase64String(application.RowVersion)}",
                auditAction,
                application.ApplicationId.ToString(),
                MinimalPayload(application)), cancellationToken);
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(cancellationToken);
            database.ChangeTracker.Clear();
            throw new PreconditionFailedAppException("Use the current application ETag.");
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }

        return await LoadStaffDetailAsync(applicationId, actor, cancellationToken);
    }

    private async Task<ApplicationDetailResult> LoadStaffDetailAsync(long applicationId, ApplicationActor actor,
        CancellationToken cancellationToken)
    {
        var scope = await ResolveStaffScopeAsync(actor, cancellationToken);
        var query = ApplyScope(database.JobApplications.AsNoTracking(), scope);
        var row = await (from application in query
            join job in database.JobOpenings.AsNoTracking() on application.JobId equals job.JobId
            join requisition in database.HiringRequisitions.AsNoTracking()
                on job.RequisitionId equals requisition.RequisitionId
            join candidate in database.Set<CandidateProfile>().AsNoTracking()
                on application.CandidateId equals candidate.CandidateId
            where application.ApplicationId == applicationId
            select new StaffDetailRow(
                application.ApplicationId,
                application.ApplicationNo,
                application.JobId,
                job.JobNo,
                job.Title,
                job.Slug,
                job.Status,
                job.DeadlineUtc,
                requisition.DepartmentId,
                application.CandidateId,
                candidate.FullName,
                application.Status,
                application.Source,
                application.AppliedAtUtc,
                application.SelectedAtUtc,
                application.UpdatedAtUtc,
                application.ResumeDocumentId,
                application.ProfileSnapshotJson,
                application.JobRequirementsSnapshotJson,
                application.RowVersion)).SingleOrDefaultAsync(cancellationToken) ?? throw Missing();

        var resume = await LoadResumeAsync(row.ResumeDocumentId, row.CandidateId, cancellationToken);
        var profile = ApplicationRules.DeserializeProfileSnapshot(row.ProfileSnapshotJson);
        var requirements = ApplicationRules.DeserializeJobRequirementsSnapshot(row.JobRequirementsSnapshotJson);
        var employee = await FindEmployeeAsync(actor.UserId, cancellationToken);
        var assignedRecruiter = employee is not null && await database.JobRecruiters.AsNoTracking().AnyAsync(
            item => item.JobId == row.JobId && item.EmployeeId == employee.EmployeeId, cancellationToken);
        var departmentManager = employee is not null && employee.DepartmentId == row.DepartmentId;
        var canScreen = actor.Permissions.Contains(PermissionCodes.ApplicationScreen);
        var canSelect = actor.Permissions.Contains(PermissionCodes.ApplicationSelect);
        var actions = new ApplicationStaffActions(
            CanScreen: assignedRecruiter && canScreen && row.Status == ApplicationStatuses.Applied,
            CanShortlist: assignedRecruiter && canScreen && row.Status == ApplicationStatuses.Screening,
            CanReject: (assignedRecruiter && canScreen && row.Status is ApplicationStatuses.Applied
                    or ApplicationStatuses.Screening or ApplicationStatuses.Shortlisted
                    or ApplicationStatuses.Interviewing)
                || (departmentManager && canSelect && row.Status == ApplicationStatuses.Selected),
            CanSelect: departmentManager && canSelect && row.Status == ApplicationStatuses.Interviewing,
            CanAddNote: assignedRecruiter && canScreen);

        var detail = new InternalApplicationDetail(
            row.ApplicationId, row.ApplicationNo, row.JobId, row.JobNo, row.JobTitle, row.JobSlug,
            row.JobStatus, AsUtc(row.DeadlineUtc), row.CandidateId, row.CandidateName, row.Status,
            row.Source, AsUtc(row.AppliedAtUtc), AsUtc(row.SelectedAtUtc), AsUtc(row.UpdatedAtUtc),
            resume, profile, requirements, actions);
        return new ApplicationDetailResult(detail, row.RowVersion);
    }

    private async Task<ApplicationDetailResult> LoadCandidateDetailAsync(long applicationId, long candidateId,
        CancellationToken cancellationToken)
    {
        var row = await (from application in database.JobApplications.AsNoTracking()
            join job in database.JobOpenings.AsNoTracking() on application.JobId equals job.JobId
            where application.ApplicationId == applicationId && application.CandidateId == candidateId
            select new CandidateDetailRow(
                application.ApplicationId,
                application.ApplicationNo,
                application.JobId,
                job.Title,
                job.Slug,
                application.Status,
                application.AppliedAtUtc,
                application.UpdatedAtUtc,
                application.ResumeDocumentId,
                application.RowVersion)).SingleOrDefaultAsync(cancellationToken) ?? throw Missing();
        var resume = await LoadResumeAsync(row.ResumeDocumentId, candidateId, cancellationToken);
        var detail = new CandidateApplicationDetail(
            row.ApplicationId, row.ApplicationNo, row.JobId, row.JobTitle, row.JobSlug,
            ApplicationStatuses.ToCandidateStatus(row.Status), AsUtc(row.AppliedAtUtc),
            AsUtc(row.UpdatedAtUtc), resume,
            new CandidateApplicationActions(ApplicationStatuses.CanWithdraw(row.Status)));
        return new ApplicationDetailResult(detail, row.RowVersion);
    }

    private async Task<ApplicationResumeView> LoadResumeAsync(long documentId, long candidateId,
        CancellationToken cancellationToken)
    {
        var document = await database.CandidateDocuments.AsNoTracking()
            .Where(item => item.DocumentId == documentId && item.CandidateId == candidateId)
            .Select(item => new ApplicationResumeView(
                item.DocumentId, item.VersionNo, item.OriginalName, item.ByteSize, item.ScanStatus,
                item.UploadedAtUtc)).SingleOrDefaultAsync(cancellationToken) ?? throw Missing();
        return document with { UploadedAtUtc = AsUtc(document.UploadedAtUtc) };
    }

    private async Task<JobApplication?> LockApplicationAsync(long applicationId, CancellationToken cancellationToken) =>
        await database.JobApplications
            .FromSqlInterpolated($"SELECT * FROM dbo.JobApplications WITH (UPDLOCK, HOLDLOCK) WHERE ApplicationId = {applicationId}")
            .SingleOrDefaultAsync(cancellationToken);

    private async Task<CandidateApplyInfo?> LoadVerifiedCandidateAsync(Guid actorUserId,
        CancellationToken cancellationToken)
    {
        var profile = await (from candidate in database.Set<CandidateProfile>().AsNoTracking()
            join user in database.Users.AsNoTracking() on candidate.UserId equals user.Id
            where candidate.UserId == actorUserId && user.IsActive && user.EmailConfirmed
            select new
            {
                candidate.CandidateId,
                candidate.FullName,
                candidate.Phone,
                candidate.Location,
                candidate.CurrentDesignation,
                candidate.ExperienceMonths,
                candidate.NoticeDays,
                candidate.PortfolioUrl,
                candidate.LinkedInUrl,
            }).SingleOrDefaultAsync(cancellationToken);
        if (profile is null)
        {
            return null;
        }

        var education = await database.Set<CandidateEducation>().AsNoTracking()
            .Where(item => item.CandidateId == profile.CandidateId)
            .OrderBy(item => item.EducationId)
            .Select(item => new ApplicationEducationSnapshot(item.Degree, item.Institution, item.PassingYear))
            .ToArrayAsync(cancellationToken);
        var experience = await database.Set<CandidateExperience>().AsNoTracking()
            .Where(item => item.CandidateId == profile.CandidateId)
            .OrderBy(item => item.ExperienceId)
            .Select(item => new ApplicationExperienceSnapshot(item.Company, item.Designation,
                item.StartDate, item.EndDate))
            .ToArrayAsync(cancellationToken);
        var skills = await (from link in database.Set<CandidateSkill>().AsNoTracking()
            join skill in database.Set<Skill>().AsNoTracking() on link.SkillId equals skill.SkillId
            where link.CandidateId == profile.CandidateId
            orderby skill.Name, skill.SkillId
            select new ApplicationSkillSnapshot(skill.SkillId, skill.Name)).ToArrayAsync(cancellationToken);
        var snapshot = new ApplicationProfileSnapshot(
            1, profile.FullName, profile.Phone, profile.Location, profile.CurrentDesignation,
            profile.ExperienceMonths, profile.NoticeDays, profile.PortfolioUrl, profile.LinkedInUrl,
            education, experience, skills);
        return new CandidateApplyInfo(profile.CandidateId, snapshot);
    }

    private async Task<StaffScope> ResolveStaffScopeAsync(ApplicationActor actor,
        CancellationToken cancellationToken)
    {
        if (actor.Permissions.Contains(PermissionCodes.RequisitionApprove))
        {
            return new StaffScope(StaffScopeKind.All, null, null);
        }

        if (actor.Permissions.Contains(PermissionCodes.JobManage))
        {
            var employee = await FindEmployeeAsync(actor.UserId, cancellationToken)
                ?? throw new ForbiddenAppException(
                    "An employee profile is required to access applications.",
                    "APPLICATION_SCOPE_REQUIRED");
            return new StaffScope(StaffScopeKind.Recruiter, employee.EmployeeId, null);
        }

        if (actor.Permissions.Contains(PermissionCodes.RequisitionCreate))
        {
            var employee = await FindEmployeeAsync(actor.UserId, cancellationToken)
                ?? throw new ForbiddenAppException(
                    "An employee profile with a department is required to access applications.",
                    "APPLICATION_SCOPE_REQUIRED");
            return new StaffScope(StaffScopeKind.Department, null, employee.DepartmentId);
        }

        if (actor.Permissions.Contains(PermissionCodes.InterviewEvaluate))
        {
            // Panel-assigned interview scope arrives with Interviews/InterviewPanel (Week 9);
            // until then fail closed with no visible applications.
            return new StaffScope(StaffScopeKind.Panel, null, null);
        }

        return new StaffScope(StaffScopeKind.None, null, null);
    }

    private IQueryable<JobApplication> ApplyScope(IQueryable<JobApplication> rows, StaffScope scope) => scope.Kind switch
    {
        StaffScopeKind.All => rows,
        StaffScopeKind.Recruiter => rows.Where(application => database.JobRecruiters.Any(item =>
            item.JobId == application.JobId && item.EmployeeId == scope.EmployeeId)),
        StaffScopeKind.Department => rows.Where(application => database.JobOpenings.Any(job =>
            job.JobId == application.JobId && database.HiringRequisitions.Any(requisition =>
                requisition.RequisitionId == job.RequisitionId && requisition.DepartmentId == scope.DepartmentId))),
        StaffScopeKind.Panel => rows.Where(application => false),
        _ => rows.Where(application => false),
    };

    private async Task<bool> IsAssignedRecruiterAsync(Guid actorUserId, long jobId,
        CancellationToken cancellationToken)
    {
        var employee = await FindEmployeeAsync(actorUserId, cancellationToken);
        return employee is not null && await database.JobRecruiters.AsNoTracking().AnyAsync(
            item => item.JobId == jobId && item.EmployeeId == employee.EmployeeId, cancellationToken);
    }

    private Task<EmployeeScope?> FindEmployeeAsync(Guid userId, CancellationToken cancellationToken) =>
        database.Set<EmployeeProfile>().AsNoTracking()
            .Where(employee => employee.UserId == userId)
            .Select(employee => new EmployeeScope(employee.EmployeeId, employee.DepartmentId))
            .SingleOrDefaultAsync(cancellationToken);

    private async Task<long> ResolveCandidateIdAsync(Guid actorUserId, CancellationToken cancellationToken) =>
        await TryResolveCandidateIdAsync(actorUserId, cancellationToken)
        ?? throw new NotFoundAppException("Candidate profile was not found.", "CANDIDATE_PROFILE_NOT_FOUND");

    private Task<long?> TryResolveCandidateIdAsync(Guid actorUserId, CancellationToken cancellationToken) =>
        database.Set<CandidateProfile>().AsNoTracking()
            .Where(candidate => candidate.UserId == actorUserId)
            .Select(candidate => (long?)candidate.CandidateId)
            .SingleOrDefaultAsync(cancellationToken);

    private async Task<int> AcquireSequenceLockAsync(CancellationToken cancellationToken)
    {
        var connection = database.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }

        await using var command = connection.CreateCommand();
        command.Transaction = database.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText =
            "DECLARE @result int; EXEC @result = sp_getapplock " +
            "@Resource = N'HireFlow.ApplicationSequence', @LockMode = 'Exclusive', " +
            "@LockOwner = 'Transaction', @LockTimeout = 10000; SELECT @result;";
        var result = await command.ExecuteScalarAsync(cancellationToken);
        return result is int value ? value : -999;
    }

    private async Task<string> NextApplicationNoAsync(int year, CancellationToken cancellationToken)
    {
        var prefix = $"APP-{year}-";
        var last = await database.JobApplications.AsNoTracking()
            .Where(application => application.ApplicationNo.StartsWith(prefix))
            .OrderByDescending(application => application.ApplicationNo.Length)
            .ThenByDescending(application => application.ApplicationNo)
            .Select(application => application.ApplicationNo).FirstOrDefaultAsync(cancellationToken);
        var next = 1;
        if (last is not null && int.TryParse(last[prefix.Length..], out var parsed) && parsed > 0)
        {
            next = parsed + 1;
        }

        return $"{prefix}{next:D4}";
    }

    /// <summary>
    /// BR-03: withdrawal/rejection must cancel scheduled interviews atomically. The Interviews table
    /// arrives with HF-902 (Week 9); this hook is intentionally a no-op until then and is called
    /// inside the same transaction so Week 9 can extend it without changing transaction boundaries.
    /// </summary>
    private static Task CancelScheduledInterviewsAsync(JobApplication application, DateTime nowUtc,
        CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// BR-03: withdrawal releases open offer reservations atomically. The JobOffers table arrives
    /// with HF-1101/HF-1102 (Week 11); this hook stays inside the withdraw transaction until then.
    /// </summary>
    private static Task ReleaseOpenOffersAsync(JobApplication application, DateTime nowUtc,
        CancellationToken cancellationToken) => Task.CompletedTask;

    private static string MinimalPayload(JobApplication application) => JsonSerializer.Serialize(new
    {
        applicationId = application.ApplicationId,
        applicationNo = application.ApplicationNo,
        jobId = application.JobId,
        status = application.Status,
    });

    private static void Require(ApplicationActor actor, string permission)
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
            throw new PreconditionFailedAppException("Use the current application ETag.");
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

    private static ValidationAppException Invalid(string field, string message) =>
        new("One or more query parameters are invalid.",
            new Dictionary<string, string[]> { [field] = [message] }, "VALIDATION_FAILED");

    private static ConflictAppException TransitionConflict(ApplicationStateException exception) =>
        new($"Application cannot '{exception.Action}' from state '{exception.FromState}'.",
            "INVALID_APPLICATION_TRANSITION");

    private static ConflictAppException Duplicate() =>
        new("You already applied for this job.", "APPLICATION_DUPLICATE");

    private static NotFoundAppException Missing() =>
        new("Application was not found.", "APPLICATION_NOT_FOUND");

    private DateTime Now() => timeProvider.GetUtcNow().UtcDateTime;

    private static DateTime AsUtc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static DateTime? AsUtc(DateTime? value) => value.HasValue ? AsUtc(value.Value) : null;

    private enum StaffScopeKind
    {
        All,
        Recruiter,
        Department,
        Panel,
        None,
    }

    private sealed record StaffScope(StaffScopeKind Kind, long? EmployeeId, long? DepartmentId);

    private sealed record EmployeeScope(long EmployeeId, long DepartmentId);

    private sealed record CandidateApplyInfo(long CandidateId, ApplicationProfileSnapshot Snapshot);

    private sealed record JobForApply(
        long JobId,
        string Status,
        DateTime DeadlineUtc,
        string Title,
        string Description,
        long LocationId,
        long WorkModeId,
        int MinExperienceMonths,
        int MaxExperienceMonths);

    private sealed record StaffDetailRow(
        long ApplicationId,
        string ApplicationNo,
        long JobId,
        string JobNo,
        string JobTitle,
        string JobSlug,
        string JobStatus,
        DateTime DeadlineUtc,
        long DepartmentId,
        long CandidateId,
        string CandidateName,
        string Status,
        string Source,
        DateTime AppliedAtUtc,
        DateTime? SelectedAtUtc,
        DateTime? UpdatedAtUtc,
        long ResumeDocumentId,
        string ProfileSnapshotJson,
        string JobRequirementsSnapshotJson,
        byte[] RowVersion);

    private sealed record CandidateDetailRow(
        long ApplicationId,
        string ApplicationNo,
        long JobId,
        string JobTitle,
        string JobSlug,
        string Status,
        DateTime AppliedAtUtc,
        DateTime? UpdatedAtUtc,
        long ResumeDocumentId,
        byte[] RowVersion);

    private sealed record SummaryRow(
        long ApplicationId,
        string ApplicationNo,
        long JobId,
        string? JobNo,
        string? JobTitle,
        long CandidateId,
        string? CandidateName,
        string Status,
        DateTime AppliedAtUtc,
        DateTime? UpdatedAtUtc);

    private sealed record CandidateSummaryRow(
        long ApplicationId,
        string ApplicationNo,
        long JobId,
        string? JobTitle,
        string? JobSlug,
        string Status,
        DateTime AppliedAtUtc);
}
