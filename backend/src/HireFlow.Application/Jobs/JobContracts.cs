using HireFlow.Application.Admin;

namespace HireFlow.Application.Jobs;

/// <summary>
/// Actor facts for job commands. Permissions come from the validated access token; the employee
/// profile (recruiter assignment / department scope) is always resolved server-side.
/// </summary>
public sealed record JobActor(Guid UserId, IReadOnlySet<string> Permissions);

/// <summary>Editable job fields accepted by create and update commands.</summary>
public sealed record JobContent(
    long RequisitionId,
    string Title,
    string Slug,
    string Description,
    long LocationId,
    long WorkModeId,
    int AllocatedVacancies,
    DateTime DeadlineUtc,
    IReadOnlyList<long> SkillIds,
    IReadOnlyList<long> RecruiterIds);

public sealed record JobQuery(
    int Page,
    int PageSize,
    string? Sort,
    string? Direction,
    string? Status,
    long? RequisitionId,
    long? LocationId,
    long? WorkModeId,
    long? SkillId,
    string? Search);

/// <summary>Action hints computed server-side from the actor's permissions, scope and BR-02 state.</summary>
public sealed record JobActions(
    bool CanEdit,
    bool CanPublish,
    bool CanHold,
    bool CanResume,
    bool CanClose,
    bool CanCancel);

public sealed record JobSkillView(long SkillId, string Name, bool Required);

public sealed record JobRecruiterView(long EmployeeId, string FullName);

public sealed record JobSummary(
    long JobId,
    string JobNo,
    long RequisitionId,
    string RequestNo,
    string Title,
    string Slug,
    string Status,
    long LocationId,
    string LocationName,
    long WorkModeId,
    string WorkModeName,
    int AllocatedVacancies,
    DateTime DeadlineUtc,
    DateTime? PublishedAtUtc,
    DateTime CreatedAtUtc,
    DateTime? UpdatedAtUtc);

public sealed record JobDetail(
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
    IReadOnlyList<JobSkillView> Skills,
    IReadOnlyList<JobRecruiterView> Recruiters,
    JobActions Actions);

public sealed record JobResult(JobDetail Detail, byte[] RowVersion);

public interface IJobService
{
    Task<PagedResult<JobSummary>> ListAsync(
        JobQuery query,
        JobActor actor,
        CancellationToken cancellationToken = default);

    Task<JobResult> GetAsync(
        long jobId,
        JobActor actor,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<JobRecruiterView>> GetRecruiterOptionsAsync(
        JobActor actor,
        CancellationToken cancellationToken = default);

    Task<JobResult> CreateAsync(
        JobContent content,
        JobActor actor,
        string traceId,
        CancellationToken cancellationToken = default);

    Task<JobResult> UpdateAsync(
        long jobId,
        JobContent content,
        byte[] expectedVersion,
        JobActor actor,
        string traceId,
        CancellationToken cancellationToken = default);

    Task<JobResult> PublishAsync(
        long jobId,
        byte[] expectedVersion,
        JobActor actor,
        string traceId,
        CancellationToken cancellationToken = default);

    Task<JobResult> HoldAsync(
        long jobId,
        string reason,
        byte[] expectedVersion,
        JobActor actor,
        string traceId,
        CancellationToken cancellationToken = default);

    Task<JobResult> ResumeAsync(
        long jobId,
        byte[] expectedVersion,
        JobActor actor,
        string traceId,
        CancellationToken cancellationToken = default);

    Task<JobResult> CloseAsync(
        long jobId,
        string reason,
        byte[] expectedVersion,
        JobActor actor,
        string traceId,
        CancellationToken cancellationToken = default);

    Task<JobResult> CancelAsync(
        long jobId,
        string reason,
        byte[] expectedVersion,
        JobActor actor,
        string traceId,
        CancellationToken cancellationToken = default);
}
