using System.Data;
using System.Text.Json;
using HireFlow.Application.Admin;
using HireFlow.Application.Authorization;
using HireFlow.Application.Common.Exceptions;
using HireFlow.Application.Common.Interfaces;
using HireFlow.Application.Common.Models;
using HireFlow.Application.Requisitions;
using HireFlow.Domain.Jobs;
using HireFlow.Domain.Organization;
using HireFlow.Domain.Requisitions;
using HireFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HireFlow.Infrastructure.Requisitions;

/// <summary>
/// Implements FR-03 / BR-01. Every transition appends the immutable approval row, the audit entry
/// and the durable outbox message inside one database transaction; managers are scoped to their
/// own department and only the requesting manager can edit, submit or cancel a draft.
/// </summary>
internal sealed class RequisitionService(
    HireFlowDbContext database,
    IAuditLogWriter audit,
    IOutboxWriter outbox,
    TimeProvider timeProvider) : IRequisitionService
{
    private const string ObjectType = "HiringRequisition";

    private static readonly string[] SortFields =
        ["requestNo", "status", "createdAtUtc", "updatedAtUtc", "expectedJoiningDate", "vacancyCount"];

    public async Task<PagedResult<RequisitionSummary>> ListAsync(RequisitionQuery query, RequisitionActor actor,
        CancellationToken cancellationToken = default)
    {
        Require(actor, PermissionCodes.RequisitionRead);
        var departmentScope = await ReadScopeDepartmentAsync(actor, cancellationToken);
        var rows = database.HiringRequisitions.AsNoTracking();
        if (departmentScope.HasValue)
        {
            rows = rows.Where(requisition => requisition.DepartmentId == departmentScope.Value);
        }

        if (query.DepartmentId.HasValue)
        {
            rows = rows.Where(requisition => requisition.DepartmentId == query.DepartmentId.Value);
        }

        var status = query.Status?.Trim();
        if (!string.IsNullOrEmpty(status))
        {
            if (!RequisitionStatuses.All.Contains(status, StringComparer.Ordinal))
            {
                throw Invalid("status", "Use a canonical requisition status.");
            }

            rows = rows.Where(requisition => requisition.Status == status);
        }

        var search = query.Search?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            rows = rows.Where(requisition => requisition.RequestNo.Contains(search)
                || requisition.Reason.Contains(search)
                || database.Set<Designation>().Any(designation => designation.DesignationId == requisition.DesignationId
                    && designation.Name.Contains(search))
                || database.Set<Department>().Any(department => department.DepartmentId == requisition.DepartmentId
                    && department.Name.Contains(search)));
        }

        if (query.FromUtc.HasValue)
        {
            var from = AsUtc(query.FromUtc.Value);
            rows = rows.Where(requisition => requisition.CreatedAtUtc >= from);
        }

        if (query.ToUtc.HasValue)
        {
            var to = AsUtc(query.ToUtc.Value);
            rows = rows.Where(requisition => requisition.CreatedAtUtc <= to);
        }

        var sort = string.IsNullOrWhiteSpace(query.Sort) ? "createdAtUtc" : query.Sort;
        var direction = string.IsNullOrWhiteSpace(query.Direction) ? "desc" : query.Direction;
        if (!SortFields.Contains(sort, StringComparer.Ordinal))
        {
            throw Invalid("sort", "Use requestNo, status, createdAtUtc, updatedAtUtc, expectedJoiningDate or vacancyCount.");
        }

        if (direction is not ("asc" or "desc"))
        {
            throw Invalid("direction", "Use asc or desc.");
        }

        var descending = direction == "desc";
        var ordered = (sort switch
        {
            "requestNo" => descending ? rows.OrderByDescending(r => r.RequestNo) : rows.OrderBy(r => r.RequestNo),
            "status" => descending ? rows.OrderByDescending(r => r.Status) : rows.OrderBy(r => r.Status),
            "updatedAtUtc" => descending ? rows.OrderByDescending(r => r.UpdatedAtUtc) : rows.OrderBy(r => r.UpdatedAtUtc),
            "expectedJoiningDate" => descending
                ? rows.OrderByDescending(r => r.ExpectedJoiningDate)
                : rows.OrderBy(r => r.ExpectedJoiningDate),
            "vacancyCount" => descending ? rows.OrderByDescending(r => r.VacancyCount) : rows.OrderBy(r => r.VacancyCount),
            _ => descending ? rows.OrderByDescending(r => r.CreatedAtUtc) : rows.OrderBy(r => r.CreatedAtUtc),
        }).ThenBy(r => r.RequisitionId);

        var total = await rows.CountAsync(cancellationToken);
        var offset = ((long)query.Page - 1) * query.PageSize;
        if (offset >= total)
        {
            return new([], query.Page, query.PageSize, total, (int)Math.Ceiling((double)total / query.PageSize));
        }

        var page = await ordered.Skip((int)offset).Take(query.PageSize).Select(requisition => new SummaryRow(
            requisition.RequisitionId,
            requisition.RequestNo,
            requisition.Status,
            requisition.DepartmentId,
            database.Set<Department>().Where(department => department.DepartmentId == requisition.DepartmentId)
                .Select(department => department.Name).FirstOrDefault(),
            requisition.DesignationId,
            database.Set<Designation>().Where(designation => designation.DesignationId == requisition.DesignationId)
                .Select(designation => designation.Name).FirstOrDefault(),
            requisition.EmploymentTypeId,
            database.Set<EmploymentType>().Where(type => type.EmploymentTypeId == requisition.EmploymentTypeId)
                .Select(type => type.Name).FirstOrDefault(),
            requisition.RequestedByEmployeeId,
            database.Set<EmployeeProfile>().Where(employee => employee.EmployeeId == requisition.RequestedByEmployeeId)
                .Select(employee => employee.FullName).FirstOrDefault(),
            requisition.VacancyCount,
            requisition.Priority,
            requisition.ExpectedJoiningDate,
            requisition.ApprovedAtUtc,
            requisition.CreatedAtUtc,
            requisition.UpdatedAtUtc)).ToArrayAsync(cancellationToken);

        var items = page.Select(row => new RequisitionSummary(
            row.RequisitionId, row.RequestNo, row.Status, row.DepartmentId, row.DepartmentName ?? string.Empty,
            row.DesignationId, row.DesignationName ?? string.Empty, row.EmploymentTypeId,
            row.EmploymentTypeName ?? string.Empty, row.RequestedByEmployeeId, row.RequestedByName ?? string.Empty,
            row.VacancyCount, row.Priority, row.ExpectedJoiningDate, AsUtc(row.ApprovedAtUtc),
            AsUtc(row.CreatedAtUtc), AsUtc(row.UpdatedAtUtc))).ToArray();
        return new(items, query.Page, query.PageSize, total, (int)Math.Ceiling((double)total / query.PageSize));
    }

    public async Task<RequisitionResult> GetAsync(long requisitionId, RequisitionActor actor,
        CancellationToken cancellationToken = default)
    {
        Require(actor, PermissionCodes.RequisitionRead);
        var departmentScope = await ReadScopeDepartmentAsync(actor, cancellationToken);
        var visible = await database.HiringRequisitions.AsNoTracking().AnyAsync(
            requisition => requisition.RequisitionId == requisitionId
                && (!departmentScope.HasValue || requisition.DepartmentId == departmentScope.Value),
            cancellationToken);
        if (!visible)
        {
            throw Missing();
        }

        return await LoadResultAsync(requisitionId, actor, cancellationToken);
    }

    public async Task<RequisitionResult> CreateAsync(RequisitionContent content, RequisitionActor actor,
        string traceId, CancellationToken cancellationToken = default)
    {
        Require(actor, PermissionCodes.RequisitionCreate);
        var normalized = RequisitionRules.NormalizeAndValidate(content);
        var employee = await FindActorEmployeeAsync(actor.UserId, cancellationToken)
            ?? throw new ForbiddenAppException("An employee profile with a department is required to create requisitions.",
                "REQUISITION_SCOPE_REQUIRED");
        if (normalized.DepartmentId != employee.DepartmentId)
        {
            throw new ForbiddenAppException("Requisitions can only be created for your own department.",
                "REQUISITION_DEPARTMENT_SCOPE");
        }

        await ValidateActiveMastersAsync(normalized, cancellationToken);
        var now = Now();
        for (var attempt = 0; ; attempt++)
        {
            await using var transaction = await database.Database.BeginTransactionAsync(
                IsolationLevel.Serializable, cancellationToken);
            try
            {
                var requisition = new HiringRequisition
                {
                    RequestNo = await NextRequestNoAsync(now.Year, cancellationToken),
                    DepartmentId = normalized.DepartmentId,
                    DesignationId = normalized.DesignationId,
                    EmploymentTypeId = normalized.EmploymentTypeId,
                    RequestedByEmployeeId = employee.EmployeeId,
                    VacancyCount = normalized.VacancyCount,
                    MinExperienceMonths = normalized.MinExperienceMonths,
                    MaxExperienceMonths = normalized.MaxExperienceMonths,
                    SalaryMin = normalized.SalaryMin,
                    SalaryMax = normalized.SalaryMax,
                    Currency = normalized.Currency,
                    Priority = normalized.Priority,
                    Reason = normalized.Reason,
                    ExpectedJoiningDate = normalized.ExpectedJoiningDate,
                    Status = RequisitionStatuses.Draft,
                    RequestVersion = 1,
                    CreatedBy = actor.UserId,
                };
                foreach (var skillId in normalized.SkillIds)
                {
                    requisition.Skills.Add(new RequisitionSkill { SkillId = skillId, Required = true });
                }

                database.HiringRequisitions.Add(requisition);
                await database.SaveChangesAsync(cancellationToken);
                await audit.WriteAsync(new AuditLogEntry(actor.UserId, ObjectType,
                    requisition.RequisitionId.ToString(), "RequisitionCreated", null, RequisitionStatuses.Draft,
                    null, traceId), cancellationToken);
                await database.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return await LoadResultAsync(requisition.RequisitionId, actor, cancellationToken);
            }
            catch (DbUpdateException exception) when (
                exception.InnerException is SqlException { Number: 2601 or 2627 } && attempt < 2)
            {
                // Concurrent creates can pick the same RequestNo before the unique index rejects one;
                // discard the failed attempt and retry with the next number in a fresh transaction.
                database.ChangeTracker.Clear();
            }
        }
    }

    public async Task<RequisitionResult> UpdateAsync(long requisitionId, RequisitionContent content,
        byte[] expectedVersion, RequisitionActor actor, string traceId, CancellationToken cancellationToken = default)
    {
        Require(actor, PermissionCodes.RequisitionCreate);
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var requisition = await database.HiringRequisitions.Include(item => item.Skills)
            .SingleOrDefaultAsync(item => item.RequisitionId == requisitionId, cancellationToken) ?? throw Missing();
        var employee = await FindActorEmployeeAsync(actor.UserId, cancellationToken);
        if (employee is null || requisition.DepartmentId != employee.DepartmentId)
        {
            // Conceal requisitions owned by another department rather than revealing their existence.
            throw Missing();
        }

        if (!IsOwner(requisition, actor, employee))
        {
            throw new ForbiddenAppException("Only the requesting manager can edit this requisition.",
                "REQUISITION_OWNER_REQUIRED");
        }

        var normalized = RequisitionRules.NormalizeAndValidate(content);
        if (normalized.DepartmentId != employee.DepartmentId)
        {
            throw new ForbiddenAppException("Requisitions can only be managed for your own department.",
                "REQUISITION_DEPARTMENT_SCOPE");
        }

        CheckVersion(requisition.RowVersion, expectedVersion);
        try
        {
            requisition.Revise(normalized.DepartmentId, normalized.DesignationId, normalized.EmploymentTypeId,
                normalized.VacancyCount, normalized.MinExperienceMonths, normalized.MaxExperienceMonths,
                normalized.SalaryMin, normalized.SalaryMax, normalized.Currency, normalized.Priority,
                normalized.Reason, normalized.ExpectedJoiningDate);
        }
        catch (RequisitionStateException exception)
        {
            throw TransitionConflict(exception);
        }

        await ValidateActiveMastersAsync(normalized, cancellationToken);
        var wanted = normalized.SkillIds.ToHashSet();
        foreach (var removed in requisition.Skills.Where(skill => !wanted.Contains(skill.SkillId)).ToArray())
        {
            database.RequisitionSkills.Remove(removed);
        }

        var present = requisition.Skills.Select(skill => skill.SkillId).ToHashSet();
        foreach (var added in normalized.SkillIds.Where(skillId => !present.Contains(skillId)))
        {
            requisition.Skills.Add(new RequisitionSkill { SkillId = added, Required = true });
        }

        requisition.UpdatedBy = actor.UserId;
        try
        {
            await audit.WriteAsync(new AuditLogEntry(actor.UserId, ObjectType, requisition.RequisitionId.ToString(),
                "RequisitionUpdated", requisition.Status, requisition.Status, null, traceId), cancellationToken);
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new PreconditionFailedAppException();
        }

        return await LoadResultAsync(requisitionId, actor, cancellationToken);
    }

    public async Task<RequisitionResult> SubmitAsync(long requisitionId, byte[] expectedVersion,
        RequisitionActor actor, string traceId, CancellationToken cancellationToken = default)
    {
        Require(actor, PermissionCodes.RequisitionCreate);
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var requisition = await database.HiringRequisitions.Include(item => item.Skills)
            .SingleOrDefaultAsync(item => item.RequisitionId == requisitionId, cancellationToken) ?? throw Missing();
        var employee = await FindActorEmployeeAsync(actor.UserId, cancellationToken);
        if (employee is null || requisition.DepartmentId != employee.DepartmentId)
        {
            throw Missing();
        }

        if (!IsOwner(requisition, actor, employee))
        {
            throw new ForbiddenAppException("Only the requesting manager can submit this requisition.",
                "REQUISITION_OWNER_REQUIRED");
        }

        CheckVersion(requisition.RowVersion, expectedVersion);
        var previous = requisition.Status;
        try
        {
            requisition.Submit();
        }
        catch (RequisitionStateException exception)
        {
            throw TransitionConflict(exception);
        }

        // Re-check fields and active masters at submission: a draft may have referenced values
        // that were deactivated after it was saved.
        var content = RequisitionRules.NormalizeAndValidate(new RequisitionContent(
            requisition.DepartmentId, requisition.DesignationId, requisition.EmploymentTypeId,
            requisition.VacancyCount, requisition.MinExperienceMonths, requisition.MaxExperienceMonths,
            requisition.SalaryMin, requisition.SalaryMax, requisition.Currency, requisition.Priority,
            requisition.Reason, requisition.ExpectedJoiningDate,
            requisition.Skills.Select(skill => skill.SkillId).Order().ToArray()));
        await ValidateActiveMastersAsync(content, cancellationToken);

        requisition.UpdatedBy = actor.UserId;
        await RecordTransitionAsync(requisition, previous, RequisitionDecisions.Submitted, null, actor, traceId,
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return await LoadResultAsync(requisitionId, actor, cancellationToken);
    }

    public Task<RequisitionResult> ApproveAsync(long requisitionId, string? comment, byte[] expectedVersion,
        RequisitionActor actor, string traceId, CancellationToken cancellationToken = default) =>
        ReviewAsync(requisitionId, RequisitionDecisions.Approved,
            RequisitionRules.NormalizeComment(comment), expectedVersion, actor, traceId, cancellationToken);

    public Task<RequisitionResult> ReturnAsync(long requisitionId, string reason, byte[] expectedVersion,
        RequisitionActor actor, string traceId, CancellationToken cancellationToken = default) =>
        ReviewAsync(requisitionId, RequisitionDecisions.Returned,
            RequisitionRules.NormalizeReason(reason), expectedVersion, actor, traceId, cancellationToken);

    public Task<RequisitionResult> RejectAsync(long requisitionId, string reason, byte[] expectedVersion,
        RequisitionActor actor, string traceId, CancellationToken cancellationToken = default) =>
        ReviewAsync(requisitionId, RequisitionDecisions.Rejected,
            RequisitionRules.NormalizeReason(reason), expectedVersion, actor, traceId, cancellationToken);

    public async Task<RequisitionResult> CancelAsync(long requisitionId, string reason, byte[] expectedVersion,
        RequisitionActor actor, string traceId, CancellationToken cancellationToken = default)
    {
        var canApprove = actor.Permissions.Contains(PermissionCodes.RequisitionApprove);
        var canCreate = actor.Permissions.Contains(PermissionCodes.RequisitionCreate);
        if (!canApprove && !canCreate)
        {
            throw new ForbiddenAppException("You do not have permission to cancel requisitions.",
                "REQUISITION_CANCEL_FORBIDDEN");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var requisition = await database.HiringRequisitions
            .SingleOrDefaultAsync(item => item.RequisitionId == requisitionId, cancellationToken) ?? throw Missing();
        var employee = await FindActorEmployeeAsync(actor.UserId, cancellationToken);
        if (!canApprove && (employee is null || requisition.DepartmentId != employee.DepartmentId))
        {
            throw Missing();
        }

        CheckVersion(requisition.RowVersion, expectedVersion);
        var previous = requisition.Status;
        if (previous is RequisitionStatuses.Draft or RequisitionStatuses.Returned)
        {
            if (!canCreate || !IsOwner(requisition, actor, employee))
            {
                throw new ForbiddenAppException("Only the requesting manager can cancel a draft requisition.",
                    "REQUISITION_CANCEL_FORBIDDEN");
            }
        }
        else if (previous == RequisitionStatuses.Approved)
        {
            if (!canApprove)
            {
                throw new ForbiddenAppException("Only an HR Head can cancel an approved requisition.",
                    "REQUISITION_CANCEL_FORBIDDEN");
            }

            // BR-01: approved cancellation requires every associated job to be closed/cancelled and no
            // outstanding offers or hires. Jobs are checked here; the offers/hires check is extended
            // in HF-1102 when those tables exist.
            var hasActiveJobs = await database.JobOpenings.AsNoTracking().AnyAsync(job =>
                job.RequisitionId == requisitionId
                && job.Status != JobStatuses.Closed
                && job.Status != JobStatuses.Cancelled, cancellationToken);
            if (hasActiveJobs)
            {
                throw new ConflictAppException(
                    "Requisition cannot be cancelled while associated jobs are still active.",
                    "REQUISITION_HAS_ACTIVE_JOBS");
            }
        }
        else
        {
            throw new ConflictAppException(
                $"Requisition cannot 'cancel' from state '{previous}'.", "INVALID_REQUISITION_TRANSITION");
        }

        var normalizedReason = RequisitionRules.NormalizeReason(reason);
        try
        {
            requisition.Cancel();
        }
        catch (RequisitionStateException exception)
        {
            throw TransitionConflict(exception);
        }

        requisition.UpdatedBy = actor.UserId;
        await RecordTransitionAsync(requisition, previous, RequisitionDecisions.Cancelled, normalizedReason, actor,
            traceId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return await LoadResultAsync(requisitionId, actor, cancellationToken);
    }

    public async Task<RequisitionHistoryResponse> HistoryAsync(long requisitionId, RequisitionActor actor,
        CancellationToken cancellationToken = default)
    {
        Require(actor, PermissionCodes.RequisitionRead);
        var departmentScope = await ReadScopeDepartmentAsync(actor, cancellationToken);
        var visible = await database.HiringRequisitions.AsNoTracking().AnyAsync(
            requisition => requisition.RequisitionId == requisitionId
                && (!departmentScope.HasValue || requisition.DepartmentId == departmentScope.Value),
            cancellationToken);
        if (!visible)
        {
            throw Missing();
        }

        var rows = await database.RequisitionApprovals.AsNoTracking()
            .Where(approval => approval.RequisitionId == requisitionId)
            .OrderBy(approval => approval.ActedAtUtc).ThenBy(approval => approval.ApprovalId)
            .Select(approval => new HistoryRow(
                approval.ApprovalId,
                approval.RequestVersion,
                approval.Decision,
                approval.Reason,
                approval.ActorUserId,
                database.Set<EmployeeProfile>().Where(employee => employee.UserId == approval.ActorUserId)
                    .Select(employee => employee.FullName).FirstOrDefault(),
                approval.ActedAtUtc)).ToArrayAsync(cancellationToken);

        var items = rows.Select(row => new RequisitionHistoryItem(row.ApprovalId, row.RequestVersion, row.Decision,
            row.Reason, row.ActorUserId, row.ActorName, AsUtc(row.ActedAtUtc))).ToArray();
        return new(items);
    }

    private async Task<RequisitionResult> ReviewAsync(long requisitionId, string decision, string? reason,
        byte[] expectedVersion, RequisitionActor actor, string traceId, CancellationToken cancellationToken)
    {
        Require(actor, PermissionCodes.RequisitionApprove);
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var requisition = await database.HiringRequisitions
            .SingleOrDefaultAsync(item => item.RequisitionId == requisitionId, cancellationToken) ?? throw Missing();
        var employee = await FindActorEmployeeAsync(actor.UserId, cancellationToken);
        if (IsOwner(requisition, actor, employee))
        {
            throw new ForbiddenAppException("You cannot approve, return or reject your own requisition.",
                "REQUISITION_SELF_APPROVAL");
        }

        CheckVersion(requisition.RowVersion, expectedVersion);
        var previous = requisition.Status;
        try
        {
            switch (decision)
            {
                case RequisitionDecisions.Approved:
                    requisition.Approve(Now());
                    break;
                case RequisitionDecisions.Returned:
                    requisition.Return();
                    break;
                case RequisitionDecisions.Rejected:
                    requisition.Reject();
                    break;
                default:
                    throw new InvalidOperationException($"Unsupported requisition review decision '{decision}'.");
            }
        }
        catch (RequisitionStateException exception)
        {
            throw TransitionConflict(exception);
        }

        requisition.UpdatedBy = actor.UserId;
        await RecordTransitionAsync(requisition, previous, decision, reason, actor, traceId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return await LoadResultAsync(requisitionId, actor, cancellationToken);
    }

    private async Task RecordTransitionAsync(HiringRequisition requisition, string fromState, string decision,
        string? reason, RequisitionActor actor, string traceId, CancellationToken cancellationToken)
    {
        var actedAt = decision == RequisitionDecisions.Approved && requisition.ApprovedAtUtc.HasValue
            ? requisition.ApprovedAtUtc.Value
            : Now();
        var approval = new RequisitionApproval
        {
            RequisitionId = requisition.RequisitionId,
            RequestVersion = requisition.RequestVersion,
            ActorUserId = actor.UserId,
            Decision = decision,
            Reason = reason,
            ActedAtUtc = actedAt,
        };
        database.RequisitionApprovals.Add(approval);
        await audit.WriteAsync(new AuditLogEntry(actor.UserId, ObjectType, requisition.RequisitionId.ToString(),
            "Requisition" + decision, fromState, requisition.Status,
            reason is null ? null : "ReasonProvided", traceId), cancellationToken);
        try
        {
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new PreconditionFailedAppException();
        }

        var payload = JsonSerializer.Serialize(new
        {
            requisitionId = requisition.RequisitionId,
            requestNo = requisition.RequestNo,
            status = requisition.Status,
        });
        await outbox.EnqueueAsync(new OutboxEnvelope(
            $"requisition-{requisition.RequisitionId}-approval-{approval.ApprovalId}-{decision.ToLowerInvariant()}",
            "Requisition" + decision,
            requisition.RequisitionId.ToString(),
            payload), cancellationToken);
        await database.SaveChangesAsync(cancellationToken);
    }

    private async Task<RequisitionResult> LoadResultAsync(long requisitionId, RequisitionActor actor,
        CancellationToken cancellationToken)
    {
        var row = await database.HiringRequisitions.AsNoTracking()
            .Where(requisition => requisition.RequisitionId == requisitionId)
            .Select(requisition => new DetailRow(
                requisition.RequisitionId,
                requisition.RequestNo,
                requisition.Status,
                requisition.DepartmentId,
                database.Set<Department>().Where(department => department.DepartmentId == requisition.DepartmentId)
                    .Select(department => department.Name).FirstOrDefault(),
                requisition.DesignationId,
                database.Set<Designation>().Where(designation => designation.DesignationId == requisition.DesignationId)
                    .Select(designation => designation.Name).FirstOrDefault(),
                requisition.EmploymentTypeId,
                database.Set<EmploymentType>().Where(type => type.EmploymentTypeId == requisition.EmploymentTypeId)
                    .Select(type => type.Name).FirstOrDefault(),
                requisition.RequestedByEmployeeId,
                database.Set<EmployeeProfile>().Where(employee => employee.EmployeeId == requisition.RequestedByEmployeeId)
                    .Select(employee => employee.FullName).FirstOrDefault(),
                requisition.RequestVersion,
                requisition.VacancyCount,
                requisition.MinExperienceMonths,
                requisition.MaxExperienceMonths,
                requisition.SalaryMin,
                requisition.SalaryMax,
                requisition.Currency,
                requisition.Priority,
                requisition.Reason,
                requisition.ExpectedJoiningDate,
                requisition.ApprovedAtUtc,
                database.RequisitionApprovals
                    .Where(approval => approval.RequisitionId == requisition.RequisitionId
                        && approval.Decision == RequisitionDecisions.Submitted)
                    .OrderByDescending(approval => approval.ApprovalId)
                    .Select(approval => (DateTime?)approval.ActedAtUtc).FirstOrDefault(),
                requisition.CreatedAtUtc,
                requisition.UpdatedAtUtc,
                requisition.RowVersion,
                requisition.CreatedBy)).SingleOrDefaultAsync(cancellationToken) ?? throw Missing();

        var skills = await database.RequisitionSkills.AsNoTracking()
            .Where(skill => skill.RequisitionId == requisitionId)
            .Join(database.Set<Skill>().AsNoTracking(), skill => skill.SkillId, master => master.SkillId,
                (skill, master) => new { master.SkillId, master.Name, skill.Required })
            .OrderBy(skill => skill.SkillId)
            .Select(skill => new RequisitionSkillView(skill.SkillId, skill.Name, skill.Required))
            .ToArrayAsync(cancellationToken);

        var employee = await FindActorEmployeeAsync(actor.UserId, cancellationToken);
        var actions = ActionsFor(row.Status, row.CreatedBy, row.RequestedByEmployeeId, actor, employee);
        var detail = new RequisitionDetail(
            row.RequisitionId, row.RequestNo, row.Status, row.DepartmentId, row.DepartmentName ?? string.Empty,
            row.DesignationId, row.DesignationName ?? string.Empty, row.EmploymentTypeId,
            row.EmploymentTypeName ?? string.Empty, row.RequestedByEmployeeId, row.RequestedByName ?? string.Empty,
            row.RequestVersion, row.VacancyCount, row.MinExperienceMonths, row.MaxExperienceMonths, row.SalaryMin, row.SalaryMax,
            row.Currency, row.Priority, row.Reason, row.ExpectedJoiningDate, AsUtc(row.ApprovedAtUtc),
            AsUtc(row.SubmittedAtUtc), AsUtc(row.CreatedAtUtc), AsUtc(row.UpdatedAtUtc), skills, actions);
        return new(detail, row.RowVersion);
    }

    private async Task ValidateActiveMastersAsync(RequisitionContent content, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var departmentActive = await database.Set<Department>().AsNoTracking()
            .Where(department => department.DepartmentId == content.DepartmentId)
            .Select(department => (bool?)department.IsActive).SingleOrDefaultAsync(cancellationToken);
        if (departmentActive != true)
        {
            errors["departmentId"] = ["Select an active department."];
        }

        var designationActive = await database.Set<Designation>().AsNoTracking()
            .Where(designation => designation.DesignationId == content.DesignationId)
            .Select(designation => (bool?)designation.IsActive).SingleOrDefaultAsync(cancellationToken);
        if (designationActive != true)
        {
            errors["designationId"] = ["Select an active designation."];
        }

        var employmentTypeActive = await database.Set<EmploymentType>().AsNoTracking()
            .Where(type => type.EmploymentTypeId == content.EmploymentTypeId)
            .Select(type => (bool?)type.IsActive).SingleOrDefaultAsync(cancellationToken);
        if (employmentTypeActive != true)
        {
            errors["employmentTypeId"] = ["Select an active employment type."];
        }

        var skillIds = content.SkillIds;
        var activeSkills = await database.Set<Skill>().AsNoTracking()
            .Where(skill => skillIds.Contains(skill.SkillId) && skill.IsActive)
            .Select(skill => skill.SkillId).ToArrayAsync(cancellationToken);
        if (activeSkills.Length != skillIds.Count)
        {
            errors["skillIds"] = ["One or more selected skills are invalid or inactive."];
        }

        if (errors.Count > 0)
        {
            throw new ValidationAppException("One or more selected master values are invalid or inactive.", errors,
                "REQUISITION_INVALID");
        }
    }

    private async Task<string> NextRequestNoAsync(int year, CancellationToken cancellationToken)
    {
        var prefix = $"REQ-{year}-";
        var last = await database.HiringRequisitions.AsNoTracking()
            .Where(requisition => requisition.RequestNo.StartsWith(prefix))
            .OrderByDescending(requisition => requisition.RequestNo.Length)
            .ThenByDescending(requisition => requisition.RequestNo)
            .Select(requisition => requisition.RequestNo).FirstOrDefaultAsync(cancellationToken);
        var next = 1;
        if (last is not null && int.TryParse(last[prefix.Length..], out var parsed) && parsed > 0)
        {
            next = parsed + 1;
        }

        return $"{prefix}{next:D4}";
    }

    private async Task<long?> ReadScopeDepartmentAsync(RequisitionActor actor, CancellationToken cancellationToken)
    {
        if (actor.Permissions.Contains(PermissionCodes.RequisitionApprove))
        {
            return null;
        }

        if (!actor.Permissions.Contains(PermissionCodes.RequisitionCreate))
        {
            // Recruiters read all requisitions so they can fund jobs from approved requests.
            return null;
        }

        var employee = await FindActorEmployeeAsync(actor.UserId, cancellationToken)
            ?? throw new ForbiddenAppException("An employee profile with a department is required to read requisitions.",
                "REQUISITION_SCOPE_REQUIRED");
        return employee.DepartmentId;
    }

    private Task<EmployeeSnapshot?> FindActorEmployeeAsync(Guid userId, CancellationToken cancellationToken) =>
        database.Set<EmployeeProfile>().AsNoTracking()
            .Where(employee => employee.UserId == userId)
            .Select(employee => new EmployeeSnapshot(employee.EmployeeId, employee.DepartmentId, employee.FullName))
            .SingleOrDefaultAsync(cancellationToken);

    private static bool IsOwner(HiringRequisition requisition, RequisitionActor actor, EmployeeSnapshot? employee) =>
        requisition.CreatedBy == actor.UserId
        || (employee is not null && employee.EmployeeId == requisition.RequestedByEmployeeId);

    private static RequisitionActions ActionsFor(string status, Guid? createdBy, long requestedByEmployeeId,
        RequisitionActor actor, EmployeeSnapshot? employee)
    {
        var hasCreate = actor.Permissions.Contains(PermissionCodes.RequisitionCreate);
        var hasApprove = actor.Permissions.Contains(PermissionCodes.RequisitionApprove);
        var isOwner = createdBy == actor.UserId || (employee is not null && employee.EmployeeId == requestedByEmployeeId);
        var editable = HiringRequisition.IsEditableState(status);
        var submitted = status == RequisitionStatuses.Submitted;
        return new RequisitionActions(
            CanEdit: hasCreate && isOwner && editable,
            CanSubmit: hasCreate && isOwner && editable,
            CanReview: hasApprove && !isOwner && submitted,
            CanCancel: (editable && hasCreate && isOwner) || (status == RequisitionStatuses.Approved && hasApprove));
    }

    private void Require(RequisitionActor actor, string permission)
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
            throw new PreconditionFailedAppException("Use the current requisition ETag.");
        }
    }

    private static ConflictAppException TransitionConflict(RequisitionStateException exception) =>
        new($"Requisition cannot '{exception.Action}' from state '{exception.FromState}'.",
            "INVALID_REQUISITION_TRANSITION");

    private static ValidationAppException Invalid(string field, string message) =>
        new("One or more query parameters are invalid.",
            new Dictionary<string, string[]> { [field] = [message] }, "VALIDATION_FAILED");

    private static NotFoundAppException Missing() =>
        new("Requisition was not found.", "REQUISITION_NOT_FOUND");

    private DateTime Now() => timeProvider.GetUtcNow().UtcDateTime;

    private static DateTime AsUtc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static DateTime? AsUtc(DateTime? value) => value.HasValue ? AsUtc(value.Value) : null;

    private sealed record EmployeeSnapshot(long EmployeeId, long DepartmentId, string FullName);

    private sealed record SummaryRow(
        long RequisitionId,
        string RequestNo,
        string Status,
        long DepartmentId,
        string? DepartmentName,
        long DesignationId,
        string? DesignationName,
        long EmploymentTypeId,
        string? EmploymentTypeName,
        long RequestedByEmployeeId,
        string? RequestedByName,
        int VacancyCount,
        string Priority,
        DateOnly ExpectedJoiningDate,
        DateTime? ApprovedAtUtc,
        DateTime CreatedAtUtc,
        DateTime? UpdatedAtUtc);

    private sealed record DetailRow(
        long RequisitionId,
        string RequestNo,
        string Status,
        long DepartmentId,
        string? DepartmentName,
        long DesignationId,
        string? DesignationName,
        long EmploymentTypeId,
        string? EmploymentTypeName,
        long RequestedByEmployeeId,
        string? RequestedByName,
        int RequestVersion,
        int VacancyCount,
        int MinExperienceMonths,
        int MaxExperienceMonths,
        decimal SalaryMin,
        decimal SalaryMax,
        string Currency,
        string Priority,
        string Reason,
        DateOnly ExpectedJoiningDate,
        DateTime? ApprovedAtUtc,
        DateTime? SubmittedAtUtc,
        DateTime CreatedAtUtc,
        DateTime? UpdatedAtUtc,
        byte[] RowVersion,
        Guid? CreatedBy);

    private sealed record HistoryRow(
        long ApprovalId,
        int RequestVersion,
        string Decision,
        string? Reason,
        Guid ActorUserId,
        string? ActorName,
        DateTime ActedAtUtc);
}
