using HireFlow.Application.Admin;

namespace HireFlow.Application.Requisitions;

/// <summary>
/// Actor facts for requisition commands. Permissions come from the validated access token; the
/// employee profile (department and ownership) is always resolved server-side.
/// </summary>
public sealed record RequisitionActor(Guid UserId, IReadOnlySet<string> Permissions);

/// <summary>Editable requisition fields accepted by create and update commands.</summary>
public sealed record RequisitionContent(
    long DepartmentId,
    long DesignationId,
    long EmploymentTypeId,
    int VacancyCount,
    int MinExperienceMonths,
    int MaxExperienceMonths,
    decimal SalaryMin,
    decimal SalaryMax,
    string Currency,
    string Priority,
    string Reason,
    DateOnly ExpectedJoiningDate,
    IReadOnlyList<long> SkillIds);

public sealed record RequisitionQuery(
    int Page,
    int PageSize,
    string? Sort,
    string? Direction,
    string? Status,
    long? DepartmentId,
    string? Search,
    DateTime? FromUtc,
    DateTime? ToUtc);

/// <summary>Action hints computed server-side from the actor's permissions and resource scope.</summary>
public sealed record RequisitionActions(bool CanEdit, bool CanSubmit, bool CanReview, bool CanCancel);

public sealed record RequisitionSkillView(long SkillId, string Name, bool Required);

public sealed record RequisitionSummary(
    long RequisitionId,
    string RequestNo,
    string Status,
    long DepartmentId,
    string DepartmentName,
    long DesignationId,
    string DesignationName,
    long EmploymentTypeId,
    string EmploymentTypeName,
    long RequestedByEmployeeId,
    string RequestedByName,
    int VacancyCount,
    string Priority,
    DateOnly ExpectedJoiningDate,
    DateTime? ApprovedAtUtc,
    DateTime CreatedAtUtc,
    DateTime? UpdatedAtUtc);

public sealed record RequisitionDetail(
    long RequisitionId,
    string RequestNo,
    string Status,
    long DepartmentId,
    string DepartmentName,
    long DesignationId,
    string DesignationName,
    long EmploymentTypeId,
    string EmploymentTypeName,
    long RequestedByEmployeeId,
    string RequestedByName,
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
    IReadOnlyList<RequisitionSkillView> Skills,
    RequisitionActions Actions);

public sealed record RequisitionResult(RequisitionDetail Detail, byte[] RowVersion);

public sealed record RequisitionHistoryItem(
    long ApprovalId,
    int RequestVersion,
    string Decision,
    string? Reason,
    Guid ActorUserId,
    string? ActorName,
    DateTime ActedAtUtc);

public sealed record RequisitionHistoryResponse(IReadOnlyList<RequisitionHistoryItem> Items);

public interface IRequisitionService
{
    Task<PagedResult<RequisitionSummary>> ListAsync(
        RequisitionQuery query,
        RequisitionActor actor,
        CancellationToken cancellationToken = default);

    Task<RequisitionResult> GetAsync(
        long requisitionId,
        RequisitionActor actor,
        CancellationToken cancellationToken = default);

    Task<RequisitionResult> CreateAsync(
        RequisitionContent content,
        RequisitionActor actor,
        string traceId,
        CancellationToken cancellationToken = default);

    Task<RequisitionResult> UpdateAsync(
        long requisitionId,
        RequisitionContent content,
        byte[] expectedVersion,
        RequisitionActor actor,
        string traceId,
        CancellationToken cancellationToken = default);

    Task<RequisitionResult> SubmitAsync(
        long requisitionId,
        byte[] expectedVersion,
        RequisitionActor actor,
        string traceId,
        CancellationToken cancellationToken = default);

    Task<RequisitionResult> ApproveAsync(
        long requisitionId,
        string? comment,
        byte[] expectedVersion,
        RequisitionActor actor,
        string traceId,
        CancellationToken cancellationToken = default);

    Task<RequisitionResult> ReturnAsync(
        long requisitionId,
        string reason,
        byte[] expectedVersion,
        RequisitionActor actor,
        string traceId,
        CancellationToken cancellationToken = default);

    Task<RequisitionResult> RejectAsync(
        long requisitionId,
        string reason,
        byte[] expectedVersion,
        RequisitionActor actor,
        string traceId,
        CancellationToken cancellationToken = default);

    Task<RequisitionResult> CancelAsync(
        long requisitionId,
        string reason,
        byte[] expectedVersion,
        RequisitionActor actor,
        string traceId,
        CancellationToken cancellationToken = default);

    Task<RequisitionHistoryResponse> HistoryAsync(
        long requisitionId,
        RequisitionActor actor,
        CancellationToken cancellationToken = default);
}
